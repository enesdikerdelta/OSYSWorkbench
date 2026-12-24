namespace OSYSWorkbench.Core.Services;

public sealed class BuildScheduler
{
    public static int DefaultWorkerCount() =>
        Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    public async Task<BuildScheduleResult> RunAsync(
        ProjectGraphSnapshot graph,
        IReadOnlyList<string> projects,
        int workerCount,
        Func<string, CancellationToken, Task<bool>> buildAsync,
        CancellationToken cancellationToken)
    {
        var pending = projects.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var affected = projects.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var succeeded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var skipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var running = new Dictionary<Task<bool>, string>();
        int workers = Math.Max(1, workerCount);

        while (pending.Count > 0 || running.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();

            foreach (string project in pending.ToArray())
            {
                if (AffectedDependencies(graph, project, affected).Any(dependency =>
                        failed.Contains(dependency) || skipped.Contains(dependency)))
                {
                    pending.Remove(project);
                    skipped.Add(project);
                }
            }

            while (running.Count < workers)
            {
                string? next = NextReady(graph, pending, affected, succeeded);
                if (next is null)
                {
                    break;
                }

                pending.Remove(next);
                running[buildAsync(next, cancellationToken)] = next;
            }

            if (running.Count == 0)
            {
                if (pending.Count == 0)
                {
                    break;
                }

                string cycle = pending
                    .OrderBy(ProjectMatcher.BuildPriority)
                    .ThenBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase)
                    .First();
                pending.Remove(cycle);
                running[buildAsync(cycle, cancellationToken)] = cycle;
            }

            Task<bool> finished = await Task.WhenAny(running.Keys).WaitAsync(cancellationToken);
            string name = running[finished];
            running.Remove(finished);
            if (await finished)
            {
                succeeded.Add(name);
            }
            else
            {
                failed.Add(name);
            }
        }

        return new BuildScheduleResult(succeeded.ToArray(), failed.ToArray(), skipped.ToArray());
    }

    private static string? NextReady(
        ProjectGraphSnapshot graph,
        HashSet<string> pending,
        HashSet<string> affected,
        HashSet<string> succeeded) =>
        pending
            .Where(project => AffectedDependencies(graph, project, affected).All(succeeded.Contains))
            .OrderBy(ProjectMatcher.BuildPriority)
            .ThenBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();

    private static IEnumerable<string> AffectedDependencies(
        ProjectGraphSnapshot graph,
        string project,
        HashSet<string> affected) =>
        graph.Dependencies[project].Where(affected.Contains);
}

public sealed record BuildScheduleResult(
    IReadOnlyList<string> Succeeded,
    IReadOnlyList<string> Failed,
    IReadOnlyList<string> Skipped);
