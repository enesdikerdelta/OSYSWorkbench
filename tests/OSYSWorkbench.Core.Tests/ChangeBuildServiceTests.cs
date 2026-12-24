using OSYSWorkbench.Core.Models;
using OSYSWorkbench.Core.Services;

namespace OSYSWorkbench.Core.Tests;

public sealed class ChangeBuildServiceTests
{
    [Fact]
    public async Task Build_SavesCheckpointOnlyWhenEveryProjectSucceeds()
    {
        string root = Directory.CreateTempSubdirectory("osys-build-").FullName;

        try
        {
            string repository = Path.Combine(root, "OSYSHub");
            Directory.CreateDirectory(repository);
            string projectDirectory = Directory.CreateDirectory(Path.Combine(repository, "OSYS.Types.Sales")).FullName;
            string project = Path.Combine(projectDirectory, "OSYS.Types.Sales.csproj");
            File.WriteAllText(project, "<Project />");
            File.WriteAllText(Path.Combine(projectDirectory, "Sale.cs"), "class Sale {}");

            var git = new FakeGitRunner(repository);
            var checkpoints = new CheckpointStore(Path.Combine(root, "checkpoints.json"));
            var settings = new SettingsStore(Path.Combine(root, "settings.json"));
            settings.Save(new WorkbenchSettings
            {
                RepositoriesFolder = root,
                ClientBin = Path.Combine(root, "client"),
                ServerBin = Path.Combine(root, "server"),
                ArtifactFolder = Path.Combine(root, "artifacts")
            });
            Directory.CreateDirectory(Path.Combine(root, "client"));
            File.WriteAllText(Path.Combine(root, "client", "OSYS.Types.Sales.dll"), "dll");

            var runner = new ScriptedRunner(git, failBuild: true);
            ChangeBuildService service = CreateService(runner, checkpoints, settings);

            BuildOutcome failed = await service.BuildAsync(repository, "Release", "2026-08-01", null, CancellationToken.None);
            Assert.False(failed.Succeeded);
            Assert.False(failed.CheckpointSaved);
            Assert.Null(checkpoints.Find(repository, "developer"));

            runner.FailBuild = false;
            BuildOutcome succeeded = await service.BuildAsync(repository, "Release", "2026-08-01", null, CancellationToken.None);
            Assert.True(succeeded.Succeeded);
            Assert.True(succeeded.CheckpointSaved);
            Assert.Equal(git.Head, checkpoints.Find(repository, "developer")!.Commit);
            Assert.True(File.Exists(Path.Combine(root, "artifacts", "OSYSHub", "developer", "client", "OSYS.Types.Sales.dll")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static ChangeBuildService CreateService(
        IProcessRunner runner,
        CheckpointStore checkpoints,
        SettingsStore settings) =>
        new(
            new GitService(runner),
            new RepositoryScanner(),
            new ProjectCatalog(),
            new ProjectMatcher(),
            new ProjectGraph(),
            new MsBuildLocator(runner),
            runner,
            new ArtifactCollector(),
            checkpoints,
            settings);

    private sealed class ScriptedRunner(FakeGitRunner git, bool failBuild) : IProcessRunner
    {
        public bool FailBuild { get; set; } = failBuild;

        public Task<ProcessResult> RunAsync(
            string fileName,
            IEnumerable<string> arguments,
            string workingDirectory,
            CancellationToken cancellationToken = default)
        {
            string[] args = arguments.ToArray();
            if (fileName.Contains("vswhere", StringComparison.OrdinalIgnoreCase) ||
                fileName.EndsWith("MSBuild.exe", StringComparison.OrdinalIgnoreCase) ||
                args.Any(argument => argument.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)))
            {
                if (fileName.Contains("vswhere", StringComparison.OrdinalIgnoreCase))
                {
                    string msbuild = Path.Combine(workingDirectory, "MSBuild.exe");
                    File.WriteAllText(msbuild, string.Empty);
                    return Task.FromResult(new ProcessResult(0, msbuild, string.Empty));
                }

                return Task.FromResult(FailBuild
                    ? new ProcessResult(1, string.Empty, "build failed")
                    : new ProcessResult(0, "Build succeeded.", string.Empty));
            }

            return git.RunAsync(fileName, args, workingDirectory, cancellationToken);
        }
    }

    private sealed class FakeGitRunner(string repository)
    {
        public string Head { get; } = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

        public Task<ProcessResult> RunAsync(
            string fileName,
            IEnumerable<string> arguments,
            string workingDirectory,
            CancellationToken cancellationToken = default)
        {
            string[] args = arguments.ToArray();
            string command = string.Join(' ', args);

            if (command.StartsWith("rev-parse --show-toplevel", StringComparison.Ordinal))
            {
                return Ok(repository);
            }

            if (command.StartsWith("rev-parse --verify HEAD", StringComparison.Ordinal) ||
                command == "rev-parse --verify HEAD^{commit}")
            {
                return Ok(Head);
            }

            if (command.Contains("HEAD^{commit}", StringComparison.Ordinal))
            {
                return Ok(Head);
            }

            if (command.StartsWith("rev-parse --abbrev-ref HEAD", StringComparison.Ordinal))
            {
                return Ok("developer");
            }

            if (command.StartsWith("log --since=", StringComparison.Ordinal))
            {
                return Ok(Head);
            }

            if (command.StartsWith("rev-parse --verify", StringComparison.Ordinal) && command.EndsWith("^", StringComparison.Ordinal))
            {
                return Task.FromResult(new ProcessResult(1, string.Empty, "no parent"));
            }

            if (command.StartsWith("log --reverse --format=", StringComparison.Ordinal))
            {
                return Ok($"{Head}\t2026-08-02T10:00:00+03:00\tAdd sale");
            }

            if (command.StartsWith("status --porcelain", StringComparison.Ordinal))
            {
                return Ok(string.Empty);
            }

            if (command.StartsWith("log --format=", StringComparison.Ordinal) ||
                command.StartsWith("diff --name-only", StringComparison.Ordinal) ||
                command.StartsWith("log --name-only", StringComparison.Ordinal))
            {
                return Ok("OSYS.Types.Sales/Sale.cs");
            }

            return Task.FromResult(new ProcessResult(1, string.Empty, $"Unexpected git command: {command}"));
        }

        private static Task<ProcessResult> Ok(string output) =>
            Task.FromResult(new ProcessResult(0, output, string.Empty));
    }
}
