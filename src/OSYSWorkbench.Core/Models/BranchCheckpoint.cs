namespace OSYSWorkbench.Core.Models;

public sealed record BranchCheckpoint(
    string Repository,
    string Branch,
    string Commit,
    DateTimeOffset SavedAt,
    string? LocalFingerprint = null);
