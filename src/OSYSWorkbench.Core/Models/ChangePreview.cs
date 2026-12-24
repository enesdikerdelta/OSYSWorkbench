namespace OSYSWorkbench.Core.Models;

public sealed record ChangePreview(
    string Repository,
    string? Branch,
    string Head,
    string? From,
    string To,
    bool IncludeFrom,
    bool NeedsStartDate,
    bool CaughtUp,
    string? LastBuiltCommit,
    DateTimeOffset? LastBuiltAt,
    string? CheckpointWarning,
    IReadOnlyList<CommitInfo> Commits,
    IReadOnlyList<ProjectEntry> Projects);
