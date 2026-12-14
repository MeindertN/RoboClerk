namespace RoboClerk.Core.Calculations;

/// <summary>Keep the original diagnostic for technical callers and a separate, safe explanation for Word.</summary>
internal sealed class TagFailure(string diagnostic, TagIssue issue, Exception? inner = null)
    : InvalidOperationException(diagnostic, inner)
{
    public TagIssue Issue { get; } = issue;
}

internal static class TagIssues
{
    // Only display short, recognisable identifiers. Raw tag text, template source and
    // exception messages can contain document content or upstream credentials.
    private static string? Identifier(string? value) =>
        value is { Length: > 0 and <= 64 } && value.All(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.')
            ? value : null;

    private static string? Label(string? value) =>
        value != null && Identifier(value.Replace(' ', '_')) != null ? value : null;

    public static TagIssue? Find(Exception error)
    {
        // Both Roslyn and the generated template renderer wrap failures in AggregateException.
        for (Exception? cause = error; cause != null; cause = cause.InnerException)
            if (cause is TagFailure failure) return failure.Issue;
        return null;
    }

    public static TagIssue Unavailable(string id, TraceEntity? type)
    {
        var target = Identifier(id);
        var kind = Label(type?.Name)?.ToLowerInvariant() ?? "item";
        return new("trace.targetUnavailable", "error",
            target == null ? "Trace target unavailable" : $"Trace target {target} is unavailable",
            $"The loaded project has no matching {kind} for this ID.",
            "Check the ID and item type. If the source changed, refresh the data sources and then the tag.",
            TargetId: target);
    }

    public static TagIssue Ambiguous(string id) =>
        new("trace.ambiguousTarget", "error", "More than one item matches",
            "Several items in the loaded project share the requested ID.",
            "Check the intended item and use a trace with the correct type and ID.", TargetId: Identifier(id));

    public static TagIssue UnknownType(string name, string id, TraceEntity? suggestion)
    {
        var target = Identifier(id);
        var title = Identifier(name) is { } alias ? $"Unknown trace type {alias}" : "Unknown trace type";
        if (target != null && Identifier(suggestion?.Abbreviation) is { } type && Label(suggestion?.Name) is { } label)
            return new("trace.unknownType", "error", title,
                $"The project recognizes item {target} as a {label.ToLowerInvariant()}.",
                $"If that is the intended item, insert Trace:{type}(id={target}), verify it, then remove the invalid tag.",
                TargetId: target);
        return new("trace.unknownType", "error", title,
            "The tag uses an item type this project does not recognize.",
            "Check the item type and ID. Insert the correct trace, verify it, then remove the invalid tag.",
            TargetId: target);
    }

    public static TagIssue LinkedItem(string sourceId, string targetId, ItemLinkType relation, bool ambiguous)
    {
        var source = Identifier(sourceId);
        var target = Identifier(targetId);
        bool parent = relation == ItemLinkType.Parent;
        var link = parent ? "parent" : "linked item";
        var item = source == null ? "This item" : $"Item {source}";
        var reference = target == null ? link : $"{link} {target}";
        return new(ambiguous ? "trace.ambiguousLink" : parent ? "trace.parentUnavailable" : "trace.linkUnavailable",
            "error", ambiguous ? "Ambiguous link" : parent ? "Parent unavailable" : "Linked item unavailable",
            ambiguous ? $"{item} refers to {reference}, but several items match that ID."
                : $"{item} refers to {reference}, which is unavailable in the loaded project.",
            $"Check the {link} relationship in the source system, then refresh the data sources and the tag.",
            source, target);
    }

    public static TagIssue Template(string? itemId) =>
        new("template.failed", "error", "Item template failed",
            Identifier(itemId) is { } id ? $"The template could not render item {id}." : "The template could not render this selection.",
            "Check the source data. If the issue persists, ask the project owner to review the item template.",
            ItemId: Identifier(itemId));

    public static TagIssue CountIncomplete() =>
        new("count.incomplete", "error", "Count unavailable", "An earlier list or counter reset failed.",
            "Correct the earlier tags and refresh all tags to recalculate the count.");

    public static TagIssue MatrixIncomplete(string? document, string? path = null) =>
        new("matrix.incomplete", "error", "Trace matrix unavailable",
            Label(document) is { } name ? $"RoboClerk could not verify all required traces in {name}."
                : "RoboClerk could not verify all required traces.",
            "Check the contributing documents for tag errors. Save and sync any changes, then refresh the matrix.",
            NestedPath: Path(path));

    public static TagIssue ForFailure(Exception error, IRoboClerkTag tag, string? path = null)
    {
        var issue = Find(error) ?? (error is TagInvalidException
            ? new TagIssue("tag.invalid", "error", "Invalid tag", "The tag definition or reference is invalid.",
                "Check the tag type, required parameters and referenced items, then refresh the tag.")
            : tag.Source == DataSource.Reference
                ? new TagIssue("reference.failed", "error", "Document reference unavailable",
                    "RoboClerk could not resolve the referenced document.",
                    "Check the referenced document in project settings, then refresh the tag.")
                : new TagIssue("render.failed", "error", "Tag refresh failed",
                    "RoboClerk could not generate the content for this tag.",
                    "Check the tag settings and retry. If the issue persists, contact the project owner."));
        return issue with { NestedPath = issue.NestedPath ?? Path(path) };
    }

    private static string? Path(string? path) => path is { Length: > 0 and <= 128 } ? path : null;
}
