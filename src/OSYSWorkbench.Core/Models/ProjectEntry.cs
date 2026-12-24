namespace OSYSWorkbench.Core.Models;

public sealed record ProjectEntry(
    string Name,
    string Path,
    string? SolutionName,
    bool Affected,
    string Reason = "up to date");
