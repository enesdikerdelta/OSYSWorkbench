using OSYSWorkbench.Core.Models;

namespace OSYSWorkbench.Core.Services;

public interface IProcessRunner
{
    Task<ProcessResult> RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        CancellationToken cancellationToken = default);
}
