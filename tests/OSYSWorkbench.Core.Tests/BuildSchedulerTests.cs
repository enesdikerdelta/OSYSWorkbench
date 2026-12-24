using OSYSWorkbench.Core.Services;

namespace OSYSWorkbench.Core.Tests;

public sealed class BuildSchedulerTests
{
    [Fact]
    public async Task RunAsync_WaitsForDependenciesAndSkipsDependentsOfAFailure()
    {
        string root = Directory.CreateTempSubdirectory("osys-schedule-").FullName;

        try
        {
            string types = CreateProject(root, "OSYS.Types.Sales", []);
            string business = CreateProject(root, "OSYS.Business.Sales", [@"C:\OSYS\Server\Bin\OSYS.Types.Sales.dll"]);
            string ui = CreateProject(root, "OSYS.UI.Sales", [@"C:\OSYS\Client\Bin\OSYS.Business.Sales.dll"]);
            string other = CreateProject(root, "OSYS.Types.Other", []);

            var graph = new ProjectGraph();
            ProjectGraphSnapshot snapshot = graph.Build(root);
            string[] projects =
            [
                Path.Combine(types, "OSYS.Types.Sales.csproj"),
                Path.Combine(business, "OSYS.Business.Sales.csproj"),
                Path.Combine(ui, "OSYS.UI.Sales.csproj"),
                Path.Combine(other, "OSYS.Types.Other.csproj")
            ];

            var started = new List<string>();
            var finished = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var gate = new object();

            BuildScheduleResult result = await new BuildScheduler().RunAsync(
                snapshot,
                projects,
                workerCount: 3,
                async (project, _) =>
                {
                    string name = Path.GetFileNameWithoutExtension(project);
                    lock (gate)
                    {
                        started.Add(name);
                        if (name == "OSYS.Business.Sales")
                        {
                            Assert.Contains("OSYS.Types.Sales", finished);
                        }

                        if (name == "OSYS.UI.Sales")
                        {
                            Assert.Contains("OSYS.Business.Sales", finished);
                        }
                    }

                    await Task.Delay(40);
                    bool ok = name != "OSYS.Business.Sales";
                    lock (gate)
                    {
                        finished.Add(name);
                    }

                    return ok;
                },
                CancellationToken.None);

            Assert.Contains(projects[0], result.Succeeded);
            Assert.Contains(projects[3], result.Succeeded);
            Assert.Contains(projects[1], result.Failed);
            Assert.Contains(projects[2], result.Skipped);
            Assert.DoesNotContain("OSYS.UI.Sales", started);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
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
