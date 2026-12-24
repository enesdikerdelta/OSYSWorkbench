namespace OSYSWorkbench.Core.Models;

public sealed record BuildOutcome(
    bool Succeeded,
    bool CheckpointSaved,
    string? SavedCommit,
    string OutputDirectory,
    IReadOnlyList<string> SuccessfulProjects,
    IReadOnlyList<string> FailedProjects,
    string Summary);
