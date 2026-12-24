using Velopack;
using Velopack.Sources;

namespace OSYSWorkbench.App.Services;

public sealed class UpdateChecker
{
    public const string RepositoryUrl = "https://github.com/enesdikerdelta/OSYSWorkbench";

    private readonly UpdateManager manager = new(new GithubSource(RepositoryUrl, null, false));

    public async Task<UpdateInfo?> CheckAsync()
    {
        try
        {
            return await manager.CheckForUpdatesAsync();
        }
        catch
        {
            return null;
        }
    }

    public async Task ApplyAsync(UpdateInfo update)
    {
        await manager.DownloadUpdatesAsync(update);
        manager.ApplyUpdatesAndRestart(update);
    }
}
