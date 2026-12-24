namespace OSYSWorkbench.Core.Services;

public sealed class RepositoryScanner
{
    public IReadOnlyList<string> Scan(string repositoriesFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoriesFolder);

        string root = Path.GetFullPath(repositoriesFolder);
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException($"Repositories folder was not found: {root}");
        }

        var repositories = new List<string>();
        if (IsGitWorkingTree(root))
        {
            repositories.Add(root);
        }

        foreach (string directory in Directory.EnumerateDirectories(root))
        {
            string name = Path.GetFileName(directory);
            if (name.StartsWith('.'))
            {
                continue;
            }

            if (IsGitWorkingTree(directory))
            {
                repositories.Add(Path.GetFullPath(directory));
            }
        }

        return repositories
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static bool IsGitWorkingTree(string path)
    {
        string gitPath = Path.Combine(path, ".git");
        return Directory.Exists(gitPath) || File.Exists(gitPath);
    }
}
