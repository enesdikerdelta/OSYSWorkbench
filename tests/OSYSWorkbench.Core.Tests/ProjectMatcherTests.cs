using OSYSWorkbench.Core.Services;

namespace OSYSWorkbench.Core.Tests;

public sealed class ProjectMatcherTests
{
    [Fact]
    public void FindAffectedProjects_MapsChangedFileToNearestProjectAndOrdersBuilds()
    {
        string root = Directory.CreateTempSubdirectory("osys-projects-").FullName;

        try
        {
            string types = CreateProject(root, "OSYS.Types.Sales");
            string business = CreateProject(root, "OSYS.Business.Sales");
            string ui = CreateProject(root, "OSYS.UI.Sales");
            File.WriteAllText(Path.Combine(types, "Sale.cs"), "class Sale {}");
            File.WriteAllText(Path.Combine(ui, "View.xaml"), "<View />");

            IReadOnlyList<string> affected = new ProjectMatcher().FindAffectedProjects(
                root,
                [
                    Path.Combine("OSYS.UI.Sales", "View.xaml"),
                    Path.Combine("OSYS.Types.Sales", "Sale.cs"),
                    "README.md"
                ]);

            Assert.Equal(
                [
                    Path.Combine(types, "OSYS.Types.Sales.csproj"),
                    Path.Combine(ui, "OSYS.UI.Sales.csproj")
                ],
                affected);
            Assert.DoesNotContain(Path.Combine(business, "OSYS.Business.Sales.csproj"), affected);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateProject(string root, string name)
    {
        string directory = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        File.WriteAllText(Path.Combine(directory, $"{name}.csproj"), "<Project />");
        return directory;
    }
}
