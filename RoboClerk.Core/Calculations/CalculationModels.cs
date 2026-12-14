namespace RoboClerk.Core.Calculations;

/// <summary>A request-owned tag. The caller supplies fresh tags in document order.</summary>
public sealed record ControlSnapshot(string Key, IRoboClerkTag Tag);

public sealed record DocumentSnapshot(string RoboClerkId, IReadOnlyList<ControlSnapshot> Controls);

/// <summary>Provenance and typed endpoints are separate. A reference is owned by its referring control.</summary>
public sealed record TraceFact(string DocumentId, string ControlKey, string NestedPath,
    string SourceType, string SourceId, string TargetType, string TargetId, bool IsReference);

/// <summary>Author-facing information scoped to its owning control. It never contributes trace evidence.</summary>
public sealed record TagIssue(string Code, string Severity, string Title, string Message, string Remedy,
    string? ItemId = null, string? TargetId = null, string? NestedPath = null);

public sealed record ControlResult(string Key, bool Success, string? Content, bool NoOutput, string? Error)
{
    public bool RequiresProject { get; init; }
    public IReadOnlyList<TagIssue> Issues { get; init; } = [];
}

public sealed record CalculationResult(bool Complete, IReadOnlyList<ControlResult> Results,
    IReadOnlyList<string> Diagnostics, IReadOnlyList<TraceFact> Evidence, bool Reusable)
{
    public IReadOnlyList<string> FilesRead { get; init; } = [];
    public IReadOnlyList<string> AdditionalDocumentIds { get; init; } = [];
}
