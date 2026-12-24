using OSYSWorkbench.Core.Services;

namespace OSYSWorkbench.Core.Tests;

public sealed class RepositoryScannerTests
{
    [Fact]
    public void Scan_FindsChildGitWorkingTrees()
    {
        string root = Directory.CreateTempSubdirectory("osys-scan-").FullName;

        try
        {
            string hub = Directory.CreateDirectory(Path.Combine(root, "OSYSHub")).FullName;
            string integration = Directory.CreateDirectory(Path.Combine(root, "IntegrationHub")).FullName;
            Directory.CreateDirectory(Path.Combine(root, "notes"));
            Directory.CreateDirectory(Path.Combine(hub, ".git"));
            File.WriteAllText(Path.Combine(integration, ".git"), "gitdir: elsewhere");

            IReadOnlyList<string> found = new RepositoryScanner().Scan(root);

            Assert.Equal(2, found.Count);
            Assert.Contains(found, path => path.EndsWith("IntegrationHub", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(found, path => path.EndsWith("OSYSHub", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Scan_IncludesTheFolderItselfWhenItIsARepository()
    {
        string root = Directory.CreateTempSubdirectory("osys-scan-self-").FullName;

        try
        {
            Directory.CreateDirectory(Path.Combine(root, ".git"));

            IReadOnlyList<string> found = new RepositoryScanner().Scan(root);

            Assert.Single(found);
            Assert.Equal(Path.GetFullPath(root), found[0]);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
