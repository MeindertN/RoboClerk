using System.Text.Json;
using RoboClerk.Core.Calculations;
using RoboClerk.Core.DocxSupport;
using RoboClerk.Server.Models;
using RoboClerk.Server.Configuration;
using RoboClerk.Server.Services.Projects;
using IConfiguration = RoboClerk.Core.Configuration.IConfiguration;

namespace RoboClerk.Server.Services.Documents;

/// <summary>Coordinates one request under the project lease. Only verified saved evidence can be reused.</summary>
internal sealed class DocumentRenderService(
    IConfiguration configuration, TemplateService templates, ProjectRevision revision,
    ProjectItemTemplateCatalog catalog, SavedDocumentStore store, CalculationFiles inputs,
    IServiceScopeFactory scopes, PerformanceSettings performance)
{
    private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();
    private const int MaxOutputCharacters = 16 * 1024 * 1024;
    // Bound retained output to the most recent complete saved calculation per project.
    private sealed record SavedCalculation(string Key, string Revision, CalculationResult Result,
        IReadOnlyDictionary<string, string> Versions, ILookup<string, TraceFact> Evidence);
    private SavedCalculation? cached;

    public void Invalidate()
    {
        cached = null;
        store.Clear();
    }

    public async Task<string?> RenderStandaloneAsync(RoboClerkContentControlTagRequest request,
        string documentId, string? originalSource)
    {
        // Legacy IDs may be non-numeric. This synthetic key is local to the single control request.
        var response = await RenderAsync(new DocumentRenderRequest
        {
            ProjectRevision = revision.Current, RoboClerkId = documentId, DocumentPath = request.DocumentId,
            RequestId = "legacy", SnapshotId = "legacy", FullSnapshot = false,
            Controls = [new("body/1", request.RoboClerkTag, OriginalSource: originalSource)]
        }, CancellationToken.None);
        if (!response.Complete)
            throw new InvalidOperationException(string.Join(" ", response.Diagnostics));
        return response.Results.Single().Content;
    }

    public async Task<DocumentRenderResult> RenderAsync(DocumentRenderRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        revision.Require(request.ProjectRevision);
        var (configured, error) = templates.ResolveDocument(request.DocumentPath);
        if (configured == null || configured.RoboClerkID != request.RoboClerkId)
            throw new ArgumentException(error ?? "The document ID does not match its configured template.");
        if (request.Mode is not ("preview" or "saved"))
            throw new ArgumentException("Mode must be preview or saved.");

        bool saved = request.Mode == "saved";
        var live = WordSnapshotReader.Parse(request.RoboClerkId, request.Controls, configuration, request.FullSnapshot, token);
        var selected = request.Selected?.ToHashSet(StringComparer.Ordinal);
        if (selected != null && (selected.Count == 0 || selected.Count != request.Selected!.Length ||
                !selected.IsSubsetOf(live.Controls.Select(c => c.Key))))
            throw new ArgumentException("Select unique controls from the submitted snapshot.");

        var operations = live.Controls.Where(c => selected == null || selected.Contains(c.Key))
            .Select(c => TagDependencies.Describe(c.Tag, configuration)).ToArray();
        if (!request.FullSnapshot && (saved || operations.Any(p => p.RequiresSnapshot)))
            throw new ArgumentException("This operation requires the full ordered document snapshot.");
        // The live controls in a saved check only determine whether the open document matches.
        HashSet<string> required = saved ? [] :
            operations.Where(p => p.RequiresProject).SelectMany(p => p.RequiredDocumentIds).ToHashSet();
        if (revision.OutOfSync && (saved || operations.Any(p => p.RequiresProject)))
            throw new RenderConflictException("Saved settings have not loaded successfully. Refresh the project.", revision.Current);
        // A storage race or a newly discovered matrix can cause one replay of pure work.
        bool retry = catalog.UsesOnlyShippedTemplates && (saved || operations.All(p => !p.External && !p.Unknown));
        for (int attempt = 0; ; attempt++)
        {
            inputs.Begin();
            try
            {
                var participating = TemplateService.GetDocxDocuments(configuration)
                    .Where(d => saved || d.RoboClerkID != live.RoboClerkId && required.Contains(d.RoboClerkID)).ToArray();
                var result = await CalculateAsync(request, saved, participating, required, live,
                    retry && attempt == 0, token);
                if (result != null)
                    return result;
                // Creators can write to request-owned tags. A retry starts from the original definitions.
                live = WordSnapshotReader.Parse(request.RoboClerkId, request.Controls, configuration, request.FullSnapshot, token);
            }
            finally
            {
                inputs.End();
            }
        }
    }

    private async Task<DocumentRenderResult?> CalculateAsync(DocumentRenderRequest request, bool saved,
        IReadOnlyList<Core.Configuration.DocumentConfig> required, HashSet<string> dependencies,
        DocumentSnapshot live, bool allowRetry, CancellationToken token)
    {
        var snapshots = new List<SavedDocumentStore.Snapshot>();
        var documents = new List<DocumentSnapshot>();
        var problems = new List<string>();
        foreach (var document in required)
        {
            try
            {
                var snapshot = await store.ReadAsync(document, token);
                documents.Add(WordSnapshotReader.Parse(snapshot.Id, snapshot.Controls, configuration, token: token));
                snapshots.Add(snapshot);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.Warn(ex, "Failed to read document {DocumentId} for analysis", document.RoboClerkID);
                problems.Add($"Could not verify {document.RoboClerkID}. {ex.Message}");
            }
        }

        var versions = snapshots.Select(s => new SavedInput(s.Id, s.Version)).ToList();
        var envelope = new DocumentRenderResult
        {
            ProjectRevision = revision.Current, DataRevision = revision.DataRevision,
            RequestId = request.RequestId, SnapshotId = request.SnapshotId,
            RoboClerkId = request.RoboClerkId, Mode = request.Mode, SavedInputs = versions
        };
        if (saved && problems.Count > 0)
            return envelope with { Diagnostics = problems };

        var target = snapshots.SingleOrDefault(s => s.Id == request.RoboClerkId);
        if (!saved)
            documents.Add(live);
        var active = documents.Single(d => d.RoboClerkId == request.RoboClerkId);
        bool matchesSaved = target != null && target.Controls.SequenceEqual(request.Controls);
        if (saved && request.Selected != null && !matchesSaved)
            throw new RenderConflictException("Selected controls differ from the saved file. Wait for sync.", revision.Current);
        var definitions = (target?.Controls ?? request.Controls).ToDictionary(c => c.Key);

        string Fingerprint() => CalculationFiles.Digest(JsonSerializer.SerializeToUtf8Bytes(new
        {
            revision.Current, request.RoboClerkId, request.Mode, request.Selected, versions,
            live = saved ? null : request.Controls
        }));
        string key = Fingerprint();
        CalculationResult calculation;
        bool cacheable = saved && performance.EnableResponseCaching && catalog.UsesOnlyShippedTemplates;
        var previous = cacheable && cached?.Revision == revision.Current ? cached : null;
        if (previous != null && previous.Key == key)
        {
            calculation = previous.Result;
            logger.Debug("Reused complete saved result for {ProjectId}/{DocumentId}", configuration.ProjectID, active.RoboClerkId);
        }
        else
        {
            var restored = new Dictionary<string, IReadOnlyList<TraceFact>>();
            if (previous != null)
            {
                foreach (var snapshot in snapshots)
                    if (previous.Versions.TryGetValue(snapshot.Id, out string? version) && version == snapshot.Version)
                        restored.Add(snapshot.Id, previous.Evidence[snapshot.Id].ToArray());
            }
            var timer = System.Diagnostics.Stopwatch.StartNew();
            using var scope = scopes.CreateScope();
            var services = scope.ServiceProvider;
            calculation = services.GetRequiredService<ProjectCalculator>()
                .Calculate(request.RoboClerkId, documents, request.Selected, token, evidenceOnly: saved,
                    additionalDocumentIds: dependencies, verifiedSavedEvidence: restored);
            logger.Debug("Calculated {ProjectId}/{DocumentId} in {Milliseconds} ms, reused {Reused} saved documents, {Facts} facts",
                configuration.ProjectID, active.RoboClerkId, timer.ElapsedMilliseconds, restored.Count, calculation.Evidence.Count);
            if (calculation.Results.Any(r => r.RequiresProject))
            {
                if (!request.FullSnapshot)
                    throw new ArgumentException("A nested matrix requires the full ordered document snapshot.");
                if (revision.OutOfSync)
                    throw new RenderConflictException("Refresh the project before calculating a nested matrix.", revision.Current);
                if (allowRetry && calculation.AdditionalDocumentIds.Count > 0)
                {
                    dependencies.UnionWith(calculation.AdditionalDocumentIds);
                    return null;
                }
            }
        }

        token.ThrowIfCancellationRequested();
        var changed = await inputs.FindChangedAsync(versions, token) ?? await store.FindChangedAsync(snapshots, token);
        token.ThrowIfCancellationRequested();
        if (changed != null)
        {
            if (allowRetry)
                return null;
            throw new RenderConflictException($"Could not verify saved input '{changed}'. Refresh again.", revision.Current);
        }

        long characters = calculation.Results.Sum(r => (long)(r.Content?.Length ?? r.Error?.Length ?? 0));
        if (saved)
            characters += calculation.Evidence.Sum(f => 160L + f.DocumentId.Length + f.ControlKey.Length + f.NestedPath.Length
                + f.SourceId.Length + f.SourceType.Length + f.TargetId.Length + f.TargetType.Length);
        string[] checkedKeys = saved ? [] : calculation.Results.Select(r => r.Key).ToArray();
        characters += checkedKeys.Sum(k => k.Length + 3L);
        if (characters > MaxOutputCharacters)
            throw new BadHttpRequestException("Rendered output is too large. Refresh a smaller selection.", 413);

        // Only expose issues from the final verified preview. Never borrow issues from saved evidence.
        var issueBudget = new PreviewIssueBudget(MaxOutputCharacters - characters);
        var controls = active.Controls.ToDictionary(c => c.Key);
        var results = calculation.Results.Select(result =>
        {
            var tag = (RoboClerkDocxTag)controls[result.Key].Tag;
            var dependencies = TagDependencies.Describe(tag, configuration);
            string guard = dependencies.IsCount ? "prefix" :
                result.RequiresProject || dependencies.RequiresProject ? "document" : "control";
            WordControlResult output;
            if (!result.Success)
                output = new(result.Key, "error", guard, Diagnostics: [result.Error ?? "Calculation failed."]);
            else if (result.NoOutput || string.IsNullOrEmpty(result.Content))
                output = new(result.Key, dependencies.IsTemplateSection ? "skip" : "noOutput", guard);
            else
                output = new(result.Key, "replace", guard, result.Content,
                    WordContentControlService.PreserveKrokiSource(tag, definitions[result.Key].Tag));
            return saved || result.Issues.Count == 0 ? output : output with { Issues = issueBudget.Take(result.Issues) };
        }).ToArray();

        bool complete = problems.Count == 0 && calculation.Complete;
        token.ThrowIfCancellationRequested();
        if (complete)
        {
            store.Publish(snapshots);
            if (cacheable && calculation.Reusable && calculation.FilesRead.Count == 0 && previous?.Key != key)
                cached = new(key, revision.Current, calculation, snapshots.ToDictionary(s => s.Id, s => s.Version),
                    calculation.Evidence.ToLookup(f => f.DocumentId));
        }
        if (!saved && (issueBudget.Truncated || results.Any(r => r.Issues.Count > 0)))
            LogPreviewIssues(request.RequestId, results, issueBudget.Truncated);
        return envelope with
        {
            Complete = complete, MatchesSaved = matchesSaved, CheckedAt = DateTime.UtcNow,
            DataRefreshedAt = revision.DataRefreshedAt, InputFingerprint = Fingerprint(),
            Results = results, Diagnostics = [..problems, ..calculation.Diagnostics],
            CheckedKeys = checkedKeys, IssuesTruncated = issueBudget.Truncated,
            Evidence = saved && complete ? calculation.Evidence : []
        };
    }

    private static void LogPreviewIssues(string requestId, WordControlResult[] results, bool truncated)
    {
        // Log identifiers and controlled codes only. Exception text, tag parameters and rendered content stay out.
        var request = requestId.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')
            ? requestId : CalculationFiles.Digest(System.Text.Encoding.UTF8.GetBytes(requestId));
        foreach (var result in results)
            foreach (var issue in result.Issues)
                logger.Warn("Word preview {RequestId} control {ControlKey} reported {IssueCode}",
                    request, result.Key.Trim(), issue.Code);
        if (truncated)
            logger.Warn("Word preview {RequestId} exceeded its tag issue limit", request);
    }

    // Limit the optional author feedback independently of the number of controls that must be returned.
    internal sealed class PreviewIssueBudget(long remainingCharacters)
    {
        private int remainingCount = 1000;
        public bool Truncated { get; private set; }

        public IReadOnlyList<TagIssue> Take(IReadOnlyList<TagIssue> issues)
        {
            int count = 0;
            foreach (var issue in issues)
            {
                long size = 128L + issue.Code.Length + issue.Severity.Length + issue.Title.Length
                    + issue.Message.Length + issue.Remedy.Length + (issue.ItemId?.Length ?? 0)
                    + (issue.TargetId?.Length ?? 0) + (issue.NestedPath?.Length ?? 0);
                if (remainingCount == 0 || size > remainingCharacters)
                {
                    Truncated = true;
                    return issues.Take(count).ToArray();
                }
                remainingCount--;
                remainingCharacters -= size;
                count++;
            }
            return issues;
        }
    }
}
