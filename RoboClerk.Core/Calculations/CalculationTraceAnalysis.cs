using RoboClerk.Core.Configuration;

namespace RoboClerk.Core.Calculations;

/// <summary>
/// One calculation owns this instance. A producer can write facts but cannot observe an
/// incomplete matrix. Only a successful control contributes to the subsequent analysis.
/// </summary>
public sealed class CalculationTraceAnalysis(IConfiguration configuration, Func<IDataSources> getDataSources)
    : TraceabilityAnalysis(configuration)
{
    private readonly List<TraceFact> facts = [];
    private readonly List<TraceFact> pending = [];
    private ILookup<string, LinkedItem>? items;
    private ILookup<string, TraceLink>? links;
    private string documentId = string.Empty;
    private string controlKey = string.Empty;
    internal string NestedPath { get; set; } = string.Empty;
    internal bool Reusable { get; set; }
    internal IReadOnlyList<TraceFact> Evidence => facts;

    internal void Reset(CancellationToken cancellation)
    {
        Cancellation = cancellation;
        ClearIssues();
        facts.Clear();
        pending.Clear();
        items = null;
        links = null;
        controlKey = string.Empty;
        Reusable = true;
    }

    internal void Begin(string document, string control)
    {
        pending.Clear();
        documentId = document;
        controlKey = control;
        NestedPath = string.Empty;
    }

    internal void Commit()
    {
        facts.AddRange(pending.Distinct());
        pending.Clear();
    }

    internal void Restore(DocumentSnapshot document, IReadOnlyList<TraceFact> evidence)
    {
        var owners = document.Controls.Select(c => c.Key).ToHashSet();
        foreach (var fact in evidence)
        {
            Cancellation.ThrowIfCancellationRequested();
            if (fact.DocumentId != document.RoboClerkId || !owners.Contains(fact.ControlKey))
                throw new ArgumentException("Saved trace evidence has a different owner.");
            facts.Add(fact);
        }
    }

    internal void FinishCollection()
    {
        pending.Clear();
        // Deduplicate relationships only here. Keep every owner in the public evidence.
        links = facts.DistinctBy(f => (f.SourceType, f.SourceId, f.TargetType, f.TargetId))
            .Select(f => new TraceLink(GetTraceEntityForID(f.SourceType), f.SourceId,
                GetTraceEntityForID(f.TargetType), f.TargetId))
            .ToLookup(link => link.Target.ID);
    }

    internal void Discard(string document, HashSet<string> owners)
    {
        facts.RemoveAll(f => f.DocumentId == document && owners.Contains(f.ControlKey));
        ClearIssues();
        FinishCollection();
    }

    private static IEnumerable<LinkedItem> ActiveItems(IDataSources data)
    {
        // Match the categories searched by DataSourcesBase.GetItem, including tests and
        // records without configured truth entities. A bare identifier must be unambiguous.
        return data.GetAllSoftwareRequirements().Cast<LinkedItem>()
            .Concat(data.GetAllSystemRequirements()).Concat(data.GetAllDocumentationRequirements())
            .Concat(data.GetAllDocContents()).Concat(data.GetAllSoftwareSystemTests())
            .Concat(data.GetAllUnitTests()).Concat(data.GetAllTestResults())
            .Concat(data.GetAllAnomalies()).Concat(data.GetAllSOUP()).Concat(data.GetAllRisks());
    }

    private IEnumerable<LinkedItem> Candidates(string id)
    {
        Cancellation.ThrowIfCancellationRequested();
        items ??= ActiveItems(getDataSources()).ToLookup(item => item.ItemID);
        return items[id];
    }

    internal LinkedItem? FindItem(string id, TraceEntity? type = null)
    {
        LinkedItem? match = null;
        foreach (var item in Candidates(id))
        {
            if (type != null && item.ItemType != type.ID)
                continue;
            if (match != null)
                throw new TagFailure($"Ambiguous trace item '{id}'. Multiple items match this identifier.", TagIssues.Ambiguous(id));
            match = item;
        }
        return match;
    }

    internal LinkedItem ResolveItem(string id, TraceEntity? type = null) =>
        FindItem(id, type) ?? throw new TagFailure($"Missing trace item '{id}' of type '{type?.ID ?? "unspecified"}'.",
            TagIssues.Unavailable(id, type));

    private TraceEntity? SuggestedType(string id)
    {
        // Suggestions are advisory. Require one active item across all types and verify that
        // the proposed abbreviation would resolve back to that item's configured type.
        var matches = Candidates(id).Take(2).ToArray();
        if (matches.Length != 1) return null;
        var entity = GetTraceEntityForID(matches[0].ItemType);
        if (entity?.EntityType != TraceEntityType.Truth || string.IsNullOrWhiteSpace(entity.Abbreviation)
            || entity.Abbreviation.Equals("Trace", StringComparison.OrdinalIgnoreCase)) return null;
        return GetTraceEntityForAnyProperty(entity.Abbreviation) == entity ? entity : null;
    }

    internal LinkedItem ResolveExplicit(IRoboClerkTag tag)
    {
        // The generic Trace:Trace tag carries only a bare ID, like bridge.AddTrace.
        var id = tag.GetParameterOrDefault("ID");
        if (string.Equals(tag.ContentCreatorID, "Trace", StringComparison.OrdinalIgnoreCase))
            return ResolveItem(id);
        var type = GetTraceEntityForAnyProperty(tag.ContentCreatorID);
        if (type == null || type.EntityType != TraceEntityType.Truth)
            throw new TagFailure($"Unknown trace entity '{tag.ContentCreatorID}'.",
                TagIssues.UnknownType(tag.ContentCreatorID, id, SuggestedType(id)));
        return ResolveItem(id, type);
    }

    public override void AddTraceTag(string docTitle, IRoboClerkTag tag)
    {
        var item = ResolveExplicit(tag);
        AddTrace(GetTraceEntityForID(item.ItemType), item.ItemID, GetTraceEntityForID(documentId), item.ItemID);
    }

    public override void AddTrace(TraceEntity source, string sourceID, TraceEntity target, string targetID)
    {
        if (links != null || string.IsNullOrEmpty(controlKey))
            throw new InvalidOperationException("Trace evidence must be recorded by an active control before matrix generation.");
        if (target?.EntityType != TraceEntityType.Document || GetTraceEntityForID(target.ID)?.EntityType != TraceEntityType.Document)
            throw new InvalidOperationException($"Unknown target document for trace '{sourceID}'.");

        if (source?.EntityType == TraceEntityType.Document)
        {
            // The legacy reference creator supplies the referenced ID in both ID arguments.
            pending.Add(new(documentId, controlKey, NestedPath, documentId, documentId, target.ID, target.ID, true));
            return;
        }

        if (source == null || GetTraceEntityForID(source.ID)?.EntityType != TraceEntityType.Truth)
            throw new InvalidOperationException($"Unknown source entity for trace '{sourceID}'.");
        if (target.ID != documentId)
            throw new InvalidOperationException($"Control in '{documentId}' cannot document item '{sourceID}' on behalf of '{target.ID}'.");
        ResolveItem(sourceID, source);
        pending.Add(new(documentId, controlKey, NestedPath, source.ID, sourceID, target.ID, target.ID, false));
    }

    private ILookup<string, TraceLink> CompletedLinks => links ??
        throw new InvalidOperationException("A producer cannot read trace results before all required controls have been evaluated.");

    // The typed row is already known. A second untyped lookup could select an unrelated item with the same ID.
    protected override Item ResolveDocumentItem(IDataSources data, LinkedItem row, TraceLink link) => row;

    // Invert the target links once per column rather than scanning every item for
    // every row. Preserve target order and the existing duplicate-link diagnostic.
    protected override Func<LinkedItem, List<LinkedItem>> TargetLookup(List<LinkedItem> targets, ItemLinkType linkType)
    {
        if (linkType == ItemLinkType.None)
            return base.TargetLookup(targets, linkType);
        var bySource = targets.SelectMany(target => target.LinkedItems.GroupBy(link => link.TargetID),
            (target, group) => (target, group)).ToLookup(entry => entry.group.Key);
        return source =>
        {
            List<LinkedItem> matches = [];
            foreach (var (target, group) in bySource[source.ItemID])
            {
                var type = group.Count() == 1 ? group.First().LinkType : target.GetItemLinkType(source);
                if (type == linkType)
                    matches.Add(target);
            }
            return matches;
        };
    }

    public override IEnumerable<TraceLink> GetTraceLinksForDocument(TraceEntity tet) => CompletedLinks[tet.ID];

    public override RoboClerkOrderedDictionary<TraceEntity, List<List<Item>>> PerformAnalysis(IDataSources data, TraceEntity truth)
    {
        _ = CompletedLinks;
        return base.PerformAnalysis(data, truth);
    }

    public override IEnumerable<TraceIssue> GetTraceIssuesForDocument(TraceEntity tet)
    {
        _ = CompletedLinks;
        return base.GetTraceIssuesForDocument(tet);
    }

    public override IEnumerable<TraceIssue> GetTraceIssuesForTruth(TraceEntity tet)
    {
        _ = CompletedLinks;
        return base.GetTraceIssuesForTruth(tet);
    }
}
