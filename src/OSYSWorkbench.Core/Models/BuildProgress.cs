namespace OSYSWorkbench.Core.Models;

public sealed record BuildProgress(
    string Message,
    string? ProjectName = null,
    bool? Succeeded = null,
    string? LogLine = null);
