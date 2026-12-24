using OSYSWorkbench.Core.Models;

namespace OSYSWorkbench.Core.Services;

public sealed class ChangeBuildService(
    GitService git,
    RepositoryScanner scanner,
    ProjectCatalog catalog,
    ProjectMatcher matcher,
    ProjectGraph graph,
    MsBuildLocator msBuild,
    IProcessRunner processRunner,
    ArtifactCollector artifacts,
    CheckpointStore checkpoints,
    SettingsStore settingsStore)
{
    public async Task<IReadOnlyList<RepositorySummary>> ListRepositoriesAsync(CancellationToken cancellationToken)
    {
        WorkbenchSettings settings = settingsStore.Load();
        if (string.IsNullOrWhiteSpace(settings.RepositoriesFolder))
        {
            return [];
        }

        var summaries = new List<RepositorySummary>();
        foreach (string path in scanner.Scan(settings.RepositoriesFolder))
        {
            summaries.Add(await SummarizeAsync(path, cancellationToken));
        }

        return summaries;
    }

    public async Task<ChangePreview> PreviewAsync(
        string repository,
        string? since,
        CancellationToken cancellationToken)
    {
        string root = await git.GetRepositoryRootAsync(repository, cancellationToken);
        string head = await git.ResolveCommitAsync(root, "HEAD", cancellationToken);
        string? branch = await git.TryGetCurrentBranchAsync(root, cancellationToken);
        BranchCheckpoint? checkpoint = branch is null ? null : checkpoints.Find(root, branch);
        IReadOnlyList<string> localFiles = await git.GetLocalChangedFilesAsync(root, cancellationToken);
        string fingerprint = git.ComputeLocalFingerprint(root, localFiles);
        bool localPending = localFiles.Count > 0 &&
            !string.Equals(checkpoint?.LocalFingerprint, fingerprint, StringComparison.Ordinal);

        if (checkpoint is null && string.IsNullOrWhiteSpace(since))
        {
            IReadOnlyList<ProjectEntry> projects = catalog.Discover(root);
            return new ChangePreview(
                root,
                branch,
                head,
                null,
                head,
                IncludeFrom: true,
                NeedsStartDate: true,
                CaughtUp: false,
                null,
                null,
                branch is null ? "Detached HEAD cannot store a last built commit." : null,
                [],
                projects);
        }

        ResolvedRange range = await ResolveRangeAsync(root, branch, checkpoint, since, head, cancellationToken);
        if (range.Warning is not null)
        {
            return new ChangePreview(
                root,
                branch,
                head,
                range.From,
                range.To,
                range.IncludeFrom,
                NeedsStartDate: true,
                CaughtUp: false,
                checkpoint?.Commit,
                checkpoint?.SavedAt,
                range.Warning,
                [],
                catalog.Discover(root));
        }

        if (range.CaughtUp && !localPending)
        {
            return new ChangePreview(
                root,
                branch,
                head,
                range.From,
                range.To,
                range.IncludeFrom,
                NeedsStartDate: false,
                CaughtUp: true,
                checkpoint?.Commit,
                checkpoint?.SavedAt,
                null,
                [],
                catalog.Discover(root));
        }

        IReadOnlyList<CommitInfo> commits = range.CaughtUp
            ? []
            : await git.GetCommitsAsync(root, range.From, range.To, range.IncludeFrom, cancellationToken);
        IReadOnlyList<string> committedFiles = range.CaughtUp
            ? []
            : await git.GetChangedFilesAsync(root, range.From, range.To, range.IncludeFrom, cancellationToken);

        var reasons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        MarkSeeds(root, committedFiles, "modified", reasons);
        if (localPending)
        {
            MarkSeeds(root, localFiles, "modified · local", reasons);
        }

        IReadOnlyList<string> affected = matcher.FindAffectedProjects(
            root,
            committedFiles.Concat(localPending ? localFiles : []));
        foreach (string project in affected)
        {
            reasons.TryAdd(project, "affected");
        }

        var affectedSet = affected.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new ChangePreview(
            root,
            branch,
            head,
            range.From,
            range.To,
            range.IncludeFrom,
            NeedsStartDate: false,
            CaughtUp: false,
            checkpoint?.Commit,
            checkpoint?.SavedAt,
            null,
            commits,
            catalog.Discover(root, affectedSet, reasons));
    }

    public async Task<BuildOutcome> BuildAsync(
        string repository,
        string configuration,
        string? since,
        IProgress<BuildProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (configuration is not ("Debug" or "Release"))
        {
            throw new ArgumentException("Configuration must be Debug or Release.");
        }

        ChangePreview preview = await PreviewAsync(repository, since, cancellationToken);
        if (!string.IsNullOrWhiteSpace(preview.CheckpointWarning))
        {
            throw new InvalidOperationException(preview.CheckpointWarning);
        }

        if (preview.NeedsStartDate)
        {
            throw new InvalidOperationException("Choose a start date before the first build on this branch.");
        }

        if (preview.CaughtUp)
        {
            return new BuildOutcome(true, false, preview.LastBuiltCommit, string.Empty, [], [], "Already built.");
        }

        WorkbenchSettings settings = settingsStore.Load();
        ProjectGraphSnapshot snapshot = graph.Build(preview.Repository);
        IReadOnlyList<string> affected = graph.Order(
            snapshot,
            preview.Projects.Where(project => project.Affected).Select(project => project.Path));

        var successful = new List<string>();
        var failed = new List<string>();
        var skipped = new List<string>();

        if (affected.Count > 0)
        {
            string msBuildPath = await msBuild.FindAsync(preview.Repository, settings.MsBuildPath, cancellationToken);
            int started = 0;
            var scheduler = new BuildScheduler();
            BuildScheduleResult schedule = await scheduler.RunAsync(
                snapshot,
                affected,
                BuildScheduler.DefaultWorkerCount(),
                async (project, token) =>
                {
                    string name = Path.GetFileNameWithoutExtension(project);
                    int current = Interlocked.Increment(ref started);
                    progress?.Report(new BuildProgress(
                        $"Building {current}/{affected.Count} · {name}",
                        name));

                    ProcessResult result = await processRunner.RunAsync(
                        msBuildPath,
                        [project, "/t:Rebuild", $"/p:Configuration={configuration}",
                         "/p:RestorePackages=true", "/p:BuildProjectReferences=false",
                         "/m:1", "/v:minimal", "/nologo"],
                        preview.Repository,
                        token);

                    string logPath = SaveProjectLog(name, result.CombinedOutput);
                    if (result.IsSuccess)
                    {
                        lock (successful)
                        {
                            successful.Add(name);
                        }

                        progress?.Report(new BuildProgress("SUCCESS", name, true, logPath));
                        return true;
                    }

                    lock (failed)
                    {
                        failed.Add(name);
                    }

                    progress?.Report(new BuildProgress("FAILED", name, false, logPath));
                    return false;
                },
                cancellationToken);

            foreach (string project in schedule.Skipped)
            {
                string name = Path.GetFileNameWithoutExtension(project);
                skipped.Add(name);
                progress?.Report(new BuildProgress("SKIPPED", name, false));
            }
        }

        string branchFolder = await git.GetSafeBranchFolderAsync(preview.Repository, cancellationToken);
        (string outputDirectory, int clientCount, int serverCount) = artifacts.Collect(
            settings,
            Path.GetFileName(preview.Repository),
            branchFolder,
            successful);

        bool checkpointSaved = false;
        string? savedCommit = preview.LastBuiltCommit;
        if (failed.Count == 0 && skipped.Count == 0 && preview.Branch is not null)
        {
            IReadOnlyList<string> localFiles = await git.GetLocalChangedFilesAsync(preview.Repository, cancellationToken);
            checkpoints.Save(new BranchCheckpoint(
                preview.Repository,
                preview.Branch,
                preview.To,
                DateTimeOffset.Now,
                git.ComputeLocalFingerprint(preview.Repository, localFiles)));
            checkpointSaved = true;
            savedCommit = preview.To;
        }

        string summary =
            $"Successful: {successful.Count}. Failed: {failed.Count}. Skipped: {skipped.Count}. " +
            $"Client DLLs: {clientCount}. Server DLLs: {serverCount}.";

        progress?.Report(new BuildProgress(summary));
        return new BuildOutcome(
            failed.Count == 0 && skipped.Count == 0,
            checkpointSaved,
            savedCommit,
            outputDirectory,
            successful,
            failed.Concat(skipped).ToArray(),
            summary);
    }

    public Task<IReadOnlyList<string>> ListBranchesAsync(string repository, CancellationToken cancellationToken) =>
        git.ListLocalBranchesAsync(repository, cancellationToken);

    public Task CheckoutAsync(string repository, string branch, CancellationToken cancellationToken) =>
        git.CheckoutAsync(repository, branch, cancellationToken);

    public Task<string?> GetCurrentBranchAsync(string repository, CancellationToken cancellationToken) =>
        git.TryGetCurrentBranchAsync(repository, cancellationToken);

    public ProjectGraphSnapshot BuildGraph(string repository) => graph.Build(repository);

    private void MarkSeeds(
        string repository,
        IEnumerable<string> changedFiles,
        string reason,
        Dictionary<string, string> reasons)
    {
        var seedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var projects = catalog.Discover(repository)
            .Select(project => new
            {
                project.Path,
                Directory = Path.GetDirectoryName(project.Path)! + Path.DirectorySeparatorChar
            })
            .OrderByDescending(project => project.Directory.Length)
            .ToArray();

        foreach (string changedFile in changedFiles)
        {
            string fullPath = Path.IsPathRooted(changedFile)
                ? Path.GetFullPath(changedFile)
                : Path.GetFullPath(Path.Combine(repository, changedFile));
            var owner = projects.FirstOrDefault(project =>
                fullPath.StartsWith(project.Directory, StringComparison.OrdinalIgnoreCase));
            if (owner is not null)
            {
                seedSet.Add(owner.Path);
            }
        }

        foreach (string seed in seedSet)
        {
            reasons[seed] = reason;
        }
    }

    private async Task<RepositorySummary> SummarizeAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            string root = await git.GetRepositoryRootAsync(path, cancellationToken);
            string head = await git.ResolveCommitAsync(root, "HEAD", cancellationToken);
            string? branch = await git.TryGetCurrentBranchAsync(root, cancellationToken);
            BranchCheckpoint? checkpoint = branch is null ? null : checkpoints.Find(root, branch);
            IReadOnlyList<string> localFiles = await git.GetLocalChangedFilesAsync(root, cancellationToken);
            string fingerprint = git.ComputeLocalFingerprint(root, localFiles);
            bool localPending = localFiles.Count > 0 &&
                !string.Equals(checkpoint?.LocalFingerprint, fingerprint, StringComparison.Ordinal);

            int waiting = 0;
            string? status = null;
            if (checkpoint is null)
            {
                status = "Needs a start date";
            }
            else
            {
                try
                {
                    string saved = await git.ResolveCommitAsync(root, checkpoint.Commit, cancellationToken);
                    if (string.Equals(saved, head, StringComparison.OrdinalIgnoreCase))
                    {
                        status = localPending ? "local changes" : "built";
                    }
                    else if (!await git.IsAncestorAsync(root, saved, head, cancellationToken))
                    {
                        status = "Checkpoint is not in this history";
                    }
                    else
                    {
                        waiting = await git.CountCommitsAsync(root, saved, head, cancellationToken);
                        status = waiting == 1 ? "1 waiting" : $"{waiting} waiting";
                        if (localPending)
                        {
                            status += " · local";
                        }
                    }
                }
                catch (InvalidOperationException)
                {
                    status = "Saved commit was not found";
                }
            }

            return new RepositorySummary(
                Path.GetFileName(root),
                root,
                branch,
                head,
                checkpoint?.Commit,
                checkpoint?.SavedAt,
                waiting,
                status);
        }
        catch (Exception exception)
        {
            return new RepositorySummary(
                Path.GetFileName(path),
                path,
                null,
                string.Empty,
                null,
                null,
                0,
                exception.Message);
        }
    }

    private async Task<ResolvedRange> ResolveRangeAsync(
        string repository,
        string? branch,
        BranchCheckpoint? checkpoint,
        string? since,
        string head,
        CancellationToken cancellationToken)
    {
        if (checkpoint is not null && string.IsNullOrWhiteSpace(since))
        {
            string saved = await git.ResolveCommitAsync(repository, checkpoint.Commit, cancellationToken);
            if (string.Equals(saved, head, StringComparison.OrdinalIgnoreCase))
            {
                return new ResolvedRange(saved, head, IncludeFrom: false, CaughtUp: true, null);
            }

            if (!await git.IsAncestorAsync(repository, saved, head, cancellationToken))
            {
                return new ResolvedRange(
                    saved,
                    head,
                    IncludeFrom: false,
                    CaughtUp: false,
                    "Saved commit is not in the history of HEAD. Choose a start date to set a new checkpoint.");
            }

            return new ResolvedRange(saved, head, IncludeFrom: false, CaughtUp: false, null);
        }

        string from = await git.FindFirstCommitSinceAsync(repository, since!, cancellationToken);
        return new ResolvedRange(from, head, IncludeFrom: true, CaughtUp: false, null);
    }

    private static string SaveProjectLog(string project, string contents)
    {
        string logDirectory = Directory.CreateDirectory(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OSYSWorkbench",
            "logs")).FullName;
        string safeProject = string.Concat(project.Select(character =>
            Path.GetInvalidFileNameChars().Contains(character) ? '_' : character));
        string logPath = Path.Combine(logDirectory, $"{safeProject}_{DateTime.Now:yyyyMMdd_HHmmss}.log");
        File.WriteAllText(logPath, contents);
        return logPath;
    }

    private sealed record ResolvedRange(
        string From,
        string To,
        bool IncludeFrom,
        bool CaughtUp,
        string? Warning);
}
