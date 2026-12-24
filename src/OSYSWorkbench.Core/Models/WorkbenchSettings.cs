namespace OSYSWorkbench.Core.Models;

public sealed class WorkbenchSettings
{
    public string RepositoriesFolder { get; set; } = string.Empty;

    public string ClientBin { get; set; } = @"C:\OSYS\Client\Bin";

    public string ServerBin { get; set; } = @"C:\OSYS\Server\Bin";

    public string ArtifactFolder { get; set; } = DefaultArtifactFolder();

    public string DefaultConfiguration { get; set; } = "Release";

    public string MsBuildPath { get; set; } = string.Empty;

    public bool WatchBranchChanges { get; set; } = true;

    public int RefreshSeconds { get; set; } = 3;

    public bool OpenArtifactsAfterBuild { get; set; }

    public static string DefaultArtifactFolder() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        "OSYSWorkbench",
        "artifacts");
}
