namespace OSYSWorkbench.Core.Services;

public sealed class ProjectMatcher(ProjectGraph graph)
{
    private static readonly HashSet<string> BuildExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".csproj", ".resx", ".xaml",
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".ico", ".svg", ".tif", ".tiff", ".webp"
    };

    public ProjectMatcher()
        : this(new ProjectGraph())
    {
    }

    public IReadOnlyList<string> FindAffectedProjects(string repository, IEnumerable<string> changedFiles)
    {
        string repositoryRoot = EnsureTrailingSeparator(Path.GetFullPath(repository));
        var projects = new ProjectCatalog()
            .Discover(repository)
            .Select(project => new
            {
                project.Path,
                Directory = EnsureTrailingSeparator(Path.GetDirectoryName(project.Path)!)
            })
            .OrderByDescending(project => project.Directory.Length)
            .ToArray();

        var seeds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string changedFile in changedFiles.Where(IsBuildInput))
        {
            string fullPath = Path.IsPathRooted(changedFile)
                ? Path.GetFullPath(changedFile)
                : Path.GetFullPath(Path.Combine(repository, changedFile));
            if (!fullPath.StartsWith(repositoryRoot, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var project = projects.FirstOrDefault(candidate =>
                fullPath.StartsWith(candidate.Directory, StringComparison.OrdinalIgnoreCase));

            if (project is not null)
            {
                seeds.Add(project.Path);
            }
        }

        ProjectGraphSnapshot snapshot = graph.Build(repository);
        return graph.ExpandWithDependents(snapshot, seeds);
    }

    public static int BuildPriority(string projectPath) => projectPath switch
    {
        var path when path.Contains("OSYS.Types.", StringComparison.OrdinalIgnoreCase) => 0,
        var path when path.Contains("OSYS.Business.", StringComparison.OrdinalIgnoreCase) => 1,
        var path when path.Contains("OSYS.Orchestration.", StringComparison.OrdinalIgnoreCase) => 2,
        var path when path.Contains("OSYS.UI.", StringComparison.OrdinalIgnoreCase) ||
                      path.Contains(".UI.", StringComparison.OrdinalIgnoreCase) => 3,
        _ => 4
    };

    private static bool IsBuildInput(string path)
    {
        string normalized = path.Replace('/', Path.DirectorySeparatorChar);
        if (normalized.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return BuildExtensions.Contains(Path.GetExtension(normalized));
    }

    private static string EnsureTrailingSeparator(string path) =>
        path.EndsWith(Path.DirectorySeparatorChar) ? path : path + Path.DirectorySeparatorChar;
}
