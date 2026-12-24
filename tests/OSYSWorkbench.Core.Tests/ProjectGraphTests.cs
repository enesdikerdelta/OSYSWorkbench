using OSYSWorkbench.Core.Services;

namespace OSYSWorkbench.Core.Tests;

public sealed class ProjectGraphTests
{
    [Fact]
    public void ExpandWithDependents_IncludesHintPathConsumersAndOrdersThemAfterTheChangedProject()
    {
        string root = Directory.CreateTempSubdirectory("osys-graph-").FullName;

        try
        {
            string types = CreateProject(root, "OSYS.Types.Sales", []);
            string business = CreateProject(
                root,
                "OSYS.Business.Sales",
                [@"C:\OSYS\Server\Bin\OSYS.Types.Sales.dll"]);
            string ui = CreateProject(
                root,
                "OSYS.UI.Sales",
                [@"C:\OSYS\Client\Bin\OSYS.Business.Sales.dll"]);

            var graph = new ProjectGraph();
            ProjectGraphSnapshot snapshot = graph.Build(root);
            IReadOnlyList<string> affected = graph.ExpandWithDependents(
                snapshot,
                [Path.Combine(types, "OSYS.Types.Sales.csproj")]);

            Assert.Equal(
                [
                    Path.Combine(types, "OSYS.Types.Sales.csproj"),
                    Path.Combine(business, "OSYS.Business.Sales.csproj"),
                    Path.Combine(ui, "OSYS.UI.Sales.csproj")
                ],
                affected);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ParsePorcelain_ReadsModifiedAndUntrackedPaths()
    {
        IReadOnlyList<string> files = GitService.ParsePorcelain(
            " M OSYS.Types.Sales/Sale.cs\0?? OSYS.Types.Sales/New.cs\0");

        Assert.Equal(
            ["OSYS.Types.Sales\\Sale.cs", "OSYS.Types.Sales\\New.cs"],
            files);
    }

    private static string CreateProject(string root, string name, string[] hintPaths)
    {
        string directory = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        string references = string.Join(
            Environment.NewLine,
            hintPaths.Select(path => $"""<Reference Include="{Path.GetFileNameWithoutExtension(path)}"><HintPath>{path}</HintPath></Reference>"""));
        File.WriteAllText(
            Path.Combine(directory, $"{name}.csproj"),
            $"""
            <Project>
              <PropertyGroup>
                <AssemblyName>{name}</AssemblyName>
              </PropertyGroup>
              <ItemGroup>
                {references}
              </ItemGroup>
            </Project>
            """);
        return directory;
    }
}
