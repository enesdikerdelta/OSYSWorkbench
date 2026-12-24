using OSYSWorkbench.Core.Models;

namespace OSYSWorkbench.Core.Services;

public sealed class MsBuildLocator(IProcessRunner processRunner)
{
    private static readonly string[] CommonPaths =
    [
        @"C:\Program Files\Microsoft Visual Studio\2022\Enterprise\MSBuild\Current\Bin\MSBuild.exe",
        @"C:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\MSBuild.exe",
        @"C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe",
        @"C:\Program Files (x86)\Microsoft Visual Studio\2019\Enterprise\MSBuild\Current\Bin\MSBuild.exe",
        @"C:\Program Files (x86)\Microsoft Visual Studio\2019\Professional\MSBuild\Current\Bin\MSBuild.exe",
        @"C:\Program Files (x86)\Microsoft Visual Studio\2019\Community\MSBuild\Current\Bin\MSBuild.exe",
        @"C:\Program Files (x86)\Microsoft Visual Studio\2019\BuildTools\MSBuild\Current\Bin\MSBuild.exe"
    ];

    public async Task<string> FindAsync(string workingDirectory, CancellationToken cancellationToken) =>
        await FindAsync(workingDirectory, explicitPath: null, cancellationToken);

    public async Task<string> FindAsync(string workingDirectory, string? explicitPath, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            string configured = Path.GetFullPath(explicitPath);
            if (File.Exists(configured))
            {
                return configured;
            }

            throw new FileNotFoundException("The configured MSBuild path was not found.", configured);
        }

        string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string vswhere = Path.Combine(programFilesX86, "Microsoft Visual Studio", "Installer", "vswhere.exe");

        if (File.Exists(vswhere))
        {
            ProcessResult result = await processRunner.RunAsync(vswhere,
                ["-latest", "-prerelease", "-products", "*", "-requires", "Microsoft.Component.MSBuild",
                 "-find", @"MSBuild\**\Bin\MSBuild.exe"], workingDirectory, cancellationToken);
            string? discovered = result.OutputLines().FirstOrDefault();
            if (result.IsSuccess && discovered is not null && File.Exists(discovered))
            {
                return discovered;
            }
        }

        return CommonPaths.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("MSBuild was not found. Install Visual Studio 2019 or 2022.");
    }
}
