using System.Text.Json;
using OSYSWorkbench.Core.Models;

namespace OSYSWorkbench.Core.Services;

public sealed class CheckpointStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly object gate = new();

    public CheckpointStore()
        : this(DefaultFilePath())
    {
    }

    public CheckpointStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = Path.GetFullPath(filePath);
    }

    public string FilePath { get; }

    public static string DefaultFilePath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OSYSWorkbench",
        "checkpoints.json");

    public static string ParsFilePath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Pars",
        "checkpoints.json");

    public BranchCheckpoint? Find(string repository, string branch)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(branch);

        lock (gate)
        {
            return Read().FirstOrDefault(entry => Matches(entry, repository, branch));
        }
    }

    public IReadOnlyList<BranchCheckpoint> List()
    {
        lock (gate)
        {
            return Read();
        }
    }

    public void Save(BranchCheckpoint checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        ArgumentException.ThrowIfNullOrWhiteSpace(checkpoint.Repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(checkpoint.Branch);
        ArgumentException.ThrowIfNullOrWhiteSpace(checkpoint.Commit);

        BranchCheckpoint normalized = checkpoint with
        {
            Repository = NormalizeRepository(checkpoint.Repository)
        };

        lock (gate)
        {
            List<BranchCheckpoint> entries = Read();
            entries.RemoveAll(entry => Matches(entry, normalized.Repository, normalized.Branch));
            entries.Add(normalized);
            Write(entries);
        }
    }

    public int ImportMissing(IEnumerable<BranchCheckpoint> incoming)
    {
        lock (gate)
        {
            List<BranchCheckpoint> entries = Read();
            int added = 0;
            foreach (BranchCheckpoint checkpoint in incoming)
            {
                if (string.IsNullOrWhiteSpace(checkpoint.Repository) ||
                    string.IsNullOrWhiteSpace(checkpoint.Branch) ||
                    string.IsNullOrWhiteSpace(checkpoint.Commit))
                {
                    continue;
                }

                BranchCheckpoint normalized = checkpoint with
                {
                    Repository = NormalizeRepository(checkpoint.Repository)
                };

                if (entries.Any(entry => Matches(entry, normalized.Repository, normalized.Branch)))
                {
                    continue;
                }

                entries.Add(normalized);
                added++;
            }

            if (added > 0)
            {
                Write(entries);
            }

            return added;
        }
    }

    private List<BranchCheckpoint> Read()
    {
        if (!File.Exists(FilePath))
        {
            return [];
        }

        string json = File.ReadAllText(FilePath);
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        CheckpointDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<CheckpointDocument>(json, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException($"Checkpoint file is invalid: {FilePath}", exception);
        }

        List<BranchCheckpoint> entries = document?.Entries ?? [];
        if (entries.Any(entry =>
                string.IsNullOrWhiteSpace(entry.Repository) ||
                string.IsNullOrWhiteSpace(entry.Branch) ||
                string.IsNullOrWhiteSpace(entry.Commit)))
        {
            throw new InvalidOperationException($"Checkpoint file is invalid: {FilePath}");
        }

        return entries;
    }

    private void Write(List<BranchCheckpoint> entries)
    {
        string? directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string temporary = Path.Combine(
            directory ?? Path.GetTempPath(),
            $".{Path.GetFileName(FilePath)}.{Guid.NewGuid():N}.tmp");
        string json = JsonSerializer.Serialize(new CheckpointDocument { Entries = entries }, JsonOptions);
        File.WriteAllText(temporary, json);
        File.Move(temporary, FilePath, overwrite: true);
    }

    private static bool Matches(BranchCheckpoint entry, string repository, string branch) =>
        string.Equals(
            NormalizeRepository(entry.Repository),
            NormalizeRepository(repository),
            StringComparison.OrdinalIgnoreCase) &&
        string.Equals(entry.Branch, branch, StringComparison.Ordinal);

    private static string NormalizeRepository(string repository) =>
        Path.GetFullPath(repository).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private sealed class CheckpointDocument
    {
        public List<BranchCheckpoint> Entries { get; set; } = [];
    }
}
