namespace OSYSWorkbench.Core.Models;

public sealed record RepositorySummary(
    string Name,
    string Path,
    string? Branch,
    string Head,
    string? LastBuiltCommit,
    DateTimeOffset? LastBuiltAt,
    int WaitingCommits,
    string? StatusMessage);
