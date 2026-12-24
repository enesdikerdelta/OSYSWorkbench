using OSYSWorkbench.Core.Models;

namespace OSYSWorkbench.Core.Services;

public sealed class ArtifactCollector
{
    public (string OutputDirectory, int ClientCount, int ServerCount) Collect(
        WorkbenchSettings settings,
        string repositoryName,
        string branchFolder,
        IEnumerable<string> successfulProjects)
    {
        string output = Path.Combine(settings.ArtifactFolder, Sanitize(repositoryName), branchFolder);
        string clientOutput = Directory.CreateDirectory(Path.Combine(output, "client")).FullName;
        string serverOutput = Directory.CreateDirectory(Path.Combine(output, "server")).FullName;

        int clientCount = 0;
        int serverCount = 0;
        foreach (string project in successfulProjects)
        {
            string dll = $"{project}.dll";
            clientCount += CopyIfPresent(Path.Combine(settings.ClientBin, dll), clientOutput);
            serverCount += CopyIfPresent(Path.Combine(settings.ServerBin, dll), serverOutput);
        }

        return (output, clientCount, serverCount);
    }

    public static string Sanitize(string name)
    {
        string trimmed = string.IsNullOrWhiteSpace(name) ? "repository" : name.Trim();
        return string.Concat(trimmed.Select(character =>
            Path.GetInvalidFileNameChars().Contains(character) ? '_' : character));
    }

    private static int CopyIfPresent(string source, string destination)
    {
        if (!File.Exists(source))
        {
            return 0;
        }

        string target = Path.Combine(destination, Path.GetFileName(source));
        try
        {
            File.Copy(source, target, overwrite: true);
            return 1;
        }
        catch (IOException)
        {
            throw new IOException(FileHolders.Describe(source));
        }
    }
}
