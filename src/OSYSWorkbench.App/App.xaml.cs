using System.Windows;
using OSYSWorkbench.Core.Services;
using Velopack;

namespace OSYSWorkbench.App;

public partial class App : Application
{
    [STAThread]
    private static void Main()
    {
        VelopackApp.Build().Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var checkpoints = new CheckpointStore();
        new ParsCheckpointImporter(checkpoints).ImportIfNeeded();

        var window = new MainWindow(
            new SettingsStore(),
            checkpoints,
            CreateBuildService(checkpoints));
        MainWindow = window;
        window.Show();
    }

    private static ChangeBuildService CreateBuildService(CheckpointStore checkpoints)
    {
        var runner = new ProcessRunner();
        var graph = new ProjectGraph();
        return new ChangeBuildService(
            new GitService(runner),
            new RepositoryScanner(),
            new ProjectCatalog(),
            new ProjectMatcher(graph),
            graph,
            new MsBuildLocator(runner),
            runner,
            new ArtifactCollector(),
            checkpoints,
            new SettingsStore());
    }
}
