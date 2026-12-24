using System.Text.RegularExpressions;
using OSYSWorkbench.Core.Models;

namespace OSYSWorkbench.Core.Services;

public sealed class ProjectCatalog
{
    private static readonly HashSet<string> SkipDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", ".vs", ".git", "node_modules"
    };

    private static readonly Regex SolutionProject = new(
        "^Project\\(\"[^\"]+\"\\)\\s*=\\s*\"(?<name>[^\"]+)\"\\s*,\\s*\"(?<path>[^\"]+)\"",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public IReadOnlyList<ProjectEntry> Discover(
        string repository,
        IReadOnlySet<string>? affectedPaths = null,
        IReadOnlyDictionary<string, string>? reasons = null)
    {
        string root = Path.GetFullPath(repository);
        var solutionByProject = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (string solution in EnumerateFiles(root, "*.sln"))
        {
            string solutionName = Path.GetFileNameWithoutExtension(solution);
            string solutionDirectory = Path.GetDirectoryName(solution)!;
            foreach (string line in File.ReadLines(solution))
            {
                Match match = SolutionProject.Match(line);
                if (!match.Success)
                {
                    continue;
                }

                string relative = match.Groups["path"].Value.Replace('/', Path.DirectorySeparatorChar);
                if (!relative.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string projectPath = Path.GetFullPath(Path.Combine(solutionDirectory, relative));
                solutionByProject.TryAdd(projectPath, solutionName);
            }
        }

        return EnumerateFiles(root, "*.csproj")
            .Select(path =>
            {
                string fullPath = Path.GetFullPath(path);
                solutionByProject.TryGetValue(fullPath, out string? solutionName);
                bool affected = affectedPaths?.Contains(fullPath) == true;
                string reason = reasons is not null && reasons.TryGetValue(fullPath, out string? value)
                    ? value
                    : affected ? "modified" : "up to date";
                return new ProjectEntry(
                    Path.GetFileNameWithoutExtension(fullPath),
                    fullPath,
                    solutionName,
                    affected,
                    reason);
            })
            .OrderBy(project => project.SolutionName ?? "Other", StringComparer.OrdinalIgnoreCase)
            .ThenBy(project => project.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static IEnumerable<string> EnumerateFiles(string root, string pattern)
    {
        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            string directory = pending.Pop();
            IEnumerable<string> children;
            try
            {
                children = Directory.EnumerateDirectories(directory);
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or DirectoryNotFoundException)
            {
                continue;
            }

            foreach (string child in children)
            {
                if (!SkipDirectories.Contains(Path.GetFileName(child)))
                {
                    pending.Push(child);
                }
            }

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(directory, pattern);
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or DirectoryNotFoundException)
            {
                continue;
            }

            foreach (string file in files)
            {
                yield return file;
            }
        }
    }
}
