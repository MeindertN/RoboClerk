using System.ComponentModel.DataAnnotations;
using RoboClerk.Core.Calculations;

namespace RoboClerk.Server.Models;

public sealed record DocumentRenderRequest
{
    [Required, MaxLength(128)] public string RequestId { get; init; } = "";
    [Required, MaxLength(128)] public string ProjectRevision { get; init; } = "";
    [Required, MaxLength(512)] public string RoboClerkId { get; init; } = "";
    [Required, MaxLength(4096)] public string DocumentPath { get; init; } = "";
    [Required, MaxLength(128)] public string SnapshotId { get; init; } = "";
    public string Mode { get; init; } = "preview";
    public bool FullSnapshot { get; init; } = true;
    public string[]? Selected { get; init; }
    public IReadOnlyList<WordControlInput> Controls { get; init; } = [];
}

public sealed record WordControlInput(string Key, string Tag, string? ParentKey = null, string? OriginalSource = null);

public sealed record WordControlResult(string Key, string Action, string Scope, string? Content = null,
    string? UpdatedTag = null, IReadOnlyList<string>? Diagnostics = null)
{
    public IReadOnlyList<TagIssue> Issues { get; init; } = [];
}

public sealed record SavedInput(string RoboClerkId, string Version);

public sealed record DocumentRenderResult
{
    public required string RequestId { get; init; }
    public required string SnapshotId { get; init; }
    public required string RoboClerkId { get; init; }
    public required string Mode { get; init; }
    public required string ProjectRevision { get; init; }
    public required string DataRevision { get; init; }
    public DateTime? DataRefreshedAt { get; init; }
    public DateTime CheckedAt { get; init; } = DateTime.UtcNow;
    public bool Complete { get; init; }
    public bool MatchesSaved { get; init; }
    public string? InputFingerprint { get; init; }
    public IReadOnlyList<SavedInput> SavedInputs { get; init; } = [];
    public IReadOnlyList<WordControlResult> Results { get; init; } = [];
    // Only requested preview owners with an outcome count as checked, including failed controls.
    public IReadOnlyList<string> CheckedKeys { get; init; } = [];
    public bool IssuesTruncated { get; init; }
    public IReadOnlyList<string> Diagnostics { get; init; } = [];
    public IReadOnlyList<TraceFact> Evidence { get; init; } = [];
}

internal sealed class RenderConflictException(string message, string revision) : Exception(message)
{
    public string ProjectRevision { get; } = revision;
}
