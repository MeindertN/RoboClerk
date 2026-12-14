using RoboClerk.ContentCreators;
using RoboClerk.Core.Configuration;

namespace RoboClerk.Core.Calculations;

/// <summary>
/// Calculates against one fixed project revision. Requests bring their own controls.
/// Counts follow document order, while matrices read the completed set of document facts.
/// </summary>
public sealed class ProjectCalculator(IConfiguration configuration, IContentCreatorFactory creators,
    CalculationTraceAnalysis analysis)
{
    public CalculationResult Calculate(string activeDocumentId, IReadOnlyList<DocumentSnapshot> documents,
        IReadOnlyCollection<string>? selected = null, CancellationToken cancellationToken = default,
        bool evidenceOnly = false, IReadOnlyCollection<string>? additionalDocumentIds = null,
        IReadOnlyDictionary<string, IReadOnlyList<TraceFact>>? verifiedSavedEvidence = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        analysis.Reset(cancellationToken);
        var byId = documents.ToDictionary(d => d.RoboClerkId);
        if (!byId.TryGetValue(activeDocumentId, out var active))
            throw new ArgumentException($"No snapshot was supplied for active document '{activeDocumentId}'.");
        var keys = active.Controls.Select(c => c.Key).ToHashSet();
        if (selected != null && (selected.Distinct().Count() != selected.Count || !keys.IsSupersetOf(selected)))
            throw new ArgumentException("Selected controls must be unique keys in the active document.");

        var requested = selected is { Count: > 0 } ? selected.ToHashSet() : keys;
        var needed = new HashSet<string>(additionalDocumentIds ?? []);
        foreach (var control in active.Controls.Where(c => requested.Contains(c.Key)))
        {
            var dependencies = TagDependencies.Describe(control.Tag, configuration);
            if (dependencies.IsMatrix)
                needed.UnionWith(dependencies.RequiredDocumentIds);
        }
        if (evidenceOnly)
            needed.UnionWith(byId.Keys);

        var run = new Calculation(configuration, creators, analysis, cancellationToken, needed);
        foreach (var id in needed.Except(byId.Keys))
            run.Fail(id, $"Missing required document '{id}'.");
        foreach (var document in documents)
        {
            bool current = document == active;
            if (!current && !needed.Contains(document.RoboClerkId))
                continue;
            // Only the host knows which saved file versions were verified for this exact project
            // generation. Live controls always execute with a clean set of contributions.
            bool restored = false;
            if (evidenceOnly && verifiedSavedEvidence != null &&
                verifiedSavedEvidence.TryGetValue(document.RoboClerkId, out var evidence))
            {
                analysis.Restore(document, evidence);
                restored = true;
                if (!current)
                    continue;
            }
            run.Collect(document, current ? requested : [], evidenceOnly, restored);
        }
        return run.Finish(active);
    }

    private sealed class Calculation(IConfiguration configuration, IContentCreatorFactory creators,
        CalculationTraceAnalysis analysis, CancellationToken cancellation, HashSet<string> needed)
    {
        private readonly DateTime now = DateTime.Now;
        private readonly List<string> diagnostics = [];
        private readonly HashSet<string> failedDocuments = [];
        private readonly HashSet<string> filesRead = [];
        private readonly HashSet<string> additional = [];
        private readonly Dictionary<string, HashSet<string>> matrixDependencies = [];
        private readonly Dictionary<string, Func<ControlResult>> outputs = [];

        public void Fail(string id, string message)
        {
            failedDocuments.Add(id);
            diagnostics.Add(message);
        }

        // A backwards walk finds just the lists and resets that can affect requested counts.
        private static HashSet<string> CountInputs(IReadOnlyList<ControlSnapshot> controls,
            Dictionary<string, TagDependencies> policies, HashSet<string> requested)
        {
            HashSet<string> inputs = [];
            HashSet<string> counting = [];
            foreach (var control in controls.Reverse())
            {
                var policy = policies[control.Key];
                if (policy.IsReset && counting.Remove(policy.EntityId!))
                    inputs.Add(control.Key);
                else if (policy.IsCount && !policy.IsReset && requested.Contains(control.Key))
                    counting.Add(policy.EntityId!);
                else if (policy.IsList && counting.Contains(policy.EntityId!))
                    inputs.Add(control.Key);
            }
            return inputs;
        }

        public void Collect(DocumentSnapshot document, HashSet<string> requested, bool evidenceOnly, bool restored)
        {
            var id = document.RoboClerkId;
            var state = configuration.Documents.Single(d => d.RoboClerkID == id).ForCalculation();
            var policies = document.Controls.ToDictionary(control => control.Key,
                control => TagDependencies.Describe(control.Tag, configuration));
            var countInputs = CountInputs(document.Controls, policies, evidenceOnly ? [] : requested);
            HashSet<string> failedCounts = [];
            foreach (var control in document.Controls)
            {
                cancellation.ThrowIfCancellationRequested();
                var key = control.Key;
                var tag = control.Tag;
                var policy = policies[key];
                bool output = requested.Contains(key) && (!evidenceOnly || policy.IsMatrix);
                bool collect = !restored && needed.Contains(id) && policy.MayProduceEvidence;
                if (!output && !collect && !countInputs.Contains(key))
                    continue;

                try
                {
                    analysis.Begin(id, key);
                    var staged = state.ForCalculation(includeCounts: true);
                    if (!output && !collect && policy.IsList)
                    {
                        var list = (MultiItemContentCreator)creators.CreateContentCreator(tag.Source, tag.ContentCreatorID);
                        list.CountSelection(tag, staged);
                        state = staged;
                        continue;
                    }
                    if (policy.IsCount && !policy.IsReset && failedCounts.Contains(policy.EntityId!))
                        throw new TagFailure($"A previous '{policy.EntityId}' list failed. Its count is incomplete.",
                            TagIssues.CountIncomplete());

                    var content = Render(tag, policy, staged, output, key, "", 0);
                    cancellation.ThrowIfCancellationRequested();
                    analysis.Commit();
                    state = staged;
                    if (policy.IsReset)
                        failedCounts.Remove(policy.EntityId!);
                    if (output)
                    {
                        bool noOutput = policy.IsReset || policy.IsTemplateSection || tag.Source == DataSource.Comment;
                        outputs[key] = () => new(key, true, noOutput ? null : content(), noOutput, null);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    if (policy.IsList || policy.IsReset)
                        failedCounts.Add(policy.EntityId!);
                    var message = $"{id}/{key}: {ex.Message}";
                    if (policy.MayProduceEvidence)
                        Fail(id, message);
                    else
                        diagnostics.Add(message);
                    if (output)
                    {
                        // Capture the nested owner now, before the next control resets the analysis.
                        var issue = TagIssues.ForFailure(ex, tag, analysis.NestedPath);
                        outputs[key] = () => new(key, false, null, false, message) { Issues = [issue] };
                    }
                }
            }
        }

        // Only the final insertion of matrix values is deferred. Producers, including
        // nested producers, run once and their output is retained for the requested controls.
        private Func<string> Render(IRoboClerkTag tag, TagDependencies policy, DocumentConfig document,
            bool output, string key, string path, int depth)
        {
            cancellation.ThrowIfCancellationRequested();
            analysis.NestedPath = path;
            if (policy.Unknown)
                throw new InvalidOperationException($"Unknown content creator '{tag.Source}:{tag.ContentCreatorID}'.");
            if (policy.IsTemplateSection)
                return () => string.Empty; // Word inserts sections. Their actual child controls are separate inputs.
            if (policy.IsMatrix)
            {
                // Matrices consume facts and produce none. When a requested control
                // generates one, ask the host to verify any newly discovered inputs.
                if (!output)
                    return () => string.Empty;
                if (!matrixDependencies.TryGetValue(key, out var required))
                    matrixDependencies[key] = required = [];
                required.UnionWith(policy.RequiredDocumentIds);
                additional.UnionWith(policy.RequiredDocumentIds.Except(needed));
                return () =>
                {
                    var incomplete = policy.RequiredDocumentIds.Where(d => !needed.Contains(d) || failedDocuments.Contains(d)).ToArray();
                    if (incomplete.Length != 0)
                        throw new TagFailure($"Incomplete trace evidence for {string.Join(", ", incomplete)}.",
                            TagIssues.MatrixIncomplete(incomplete[0], path));
                    return creators.CreateContentCreator(tag.Source, tag.ContentCreatorID).GetContent(tag, document);
                };
            }
            if (policy.External && (!output || depth > 0))
                throw new InvalidOperationException($"'{tag.ContentCreatorID}' requires an explicit output request.");
            if (policy.FileName != null)
                filesRead.Add(policy.FileName);
            if (policy.External || policy.UsesClock || policy.FileName != null)
                analysis.Reusable = false;

            string content = tag.Source switch
            {
                DataSource.Config => configuration.ConfigVals.GetValue(tag.GetParameterOrDefault("key", tag.ContentCreatorID)),
                DataSource.Reference => Reference.Render(tag, document, configuration, analysis),
                _ when policy.UsesClock => now.ToString("yyyy/MM/dd HH:mm"),
                _ => creators.CreateContentCreator(tag.Source, tag.ContentCreatorID).GetContent(tag, document)
            };
            if (!content.Contains("@@", StringComparison.Ordinal))
                return () => content;
            if (depth >= TagRenderingService.MaxNestedPasses)
                throw new InvalidOperationException("Nested tag cycle or expansion limit reached.");

            var nested = RoboClerkTextParser.ExtractRoboClerkTags(content);
            var parts = new List<Func<string>>();
            for (int i = 0; i < nested.Count; i++)
            {
                var child = nested[i];
                parts.Add(Render(child, TagDependencies.Describe(child, configuration), document.ForCalculation(),
                    output, key, $"{path}/{i}", depth + 1));
            }
            return () =>
            {
                for (int i = 0; i < nested.Count; i++)
                    nested[i].Contents = parts[i]();
                return RoboClerkTextParser.ReInsertRoboClerkTags(content, nested);
            };
        }

        public CalculationResult Finish(DocumentSnapshot active)
        {
            analysis.FinishCollection();
            var results = new List<ControlResult>();
            HashSet<string> failedOwners = [];
            foreach (var control in active.Controls)
            {
                cancellation.ThrowIfCancellationRequested();
                if (!outputs.TryGetValue(control.Key, out var render))
                    continue;
                try
                {
                    results.Add(render() with { RequiresProject = matrixDependencies.ContainsKey(control.Key) });
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    string message = $"{active.RoboClerkId}/{control.Key}: {ex.Message}";
                    diagnostics.Add(message);
                    results.Add(new(control.Key, false, null, false, message)
                    {
                        RequiresProject = matrixDependencies.ContainsKey(control.Key),
                        Issues = [TagIssues.ForFailure(ex, control.Tag)]
                    });
                    if (!TagDependencies.Describe(control.Tag, configuration).IsMatrix)
                        failedOwners.Add(control.Key);
                }
            }
            if (failedOwners.Count > 0)
            {
                // A nested matrix can fail after the parent's facts were staged. Invalidate
                // every output which could have consumed them, including earlier matrices.
                var indices = results.Select((result, index) => (result.Key, index)).ToDictionary(r => r.Key, r => r.index);
                HashSet<string> failedCounts = [];
                foreach (var control in active.Controls)
                {
                    var policy = TagDependencies.Describe(control.Tag, configuration);
                    if (policy.IsReset)
                        failedCounts.Remove(policy.EntityId!);
                    if (!indices.TryGetValue(control.Key, out int i))
                        continue;
                    var result = results[i];
                    bool dependsOnFailure = matrixDependencies.TryGetValue(result.Key, out var required)
                        && required.Contains(active.RoboClerkId);
                    if (result.Success && (dependsOnFailure || (policy.IsCount && failedCounts.Contains(policy.EntityId!))))
                    {
                        var message = $"{active.RoboClerkId}/{result.Key}: Incomplete nested trace evidence.";
                        diagnostics.Add(message);
                        results[i] = result with
                        {
                            Success = false, Content = null, Error = message,
                            Issues = [dependsOnFailure ? TagIssues.MatrixIncomplete(active.RoboClerkId) : TagIssues.CountIncomplete()]
                        };
                        failedOwners.Add(result.Key);
                    }
                    if (policy.IsList && failedOwners.Contains(control.Key))
                        failedCounts.Add(policy.EntityId!);
                }
                analysis.Discard(active.RoboClerkId, failedOwners);
            }
            cancellation.ThrowIfCancellationRequested();
            bool complete = diagnostics.Count == 0;
            return new(complete, results, diagnostics, analysis.Evidence.ToArray(), complete && analysis.Reusable)
                { FilesRead = filesRead.ToArray(), AdditionalDocumentIds = additional.ToArray() };
        }
    }
}
