using System.Text.Json;
using OSYSWorkbench.Core.Models;

namespace OSYSWorkbench.Core.Services;

public sealed class ParsCheckpointImporter(CheckpointStore checkpoints)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public int ImportIfNeeded(string? parsCheckpointPath = null)
    {
        if (File.Exists(checkpoints.FilePath))
        {
            return 0;
        }

        string source = parsCheckpointPath ?? CheckpointStore.ParsFilePath();
        if (!File.Exists(source))
        {
            return 0;
        }

        string json = File.ReadAllText(source);
        if (string.IsNullOrWhiteSpace(json))
        {
            return 0;
        }

        ParsDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<ParsDocument>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return 0;
        }

        return checkpoints.ImportMissing(document?.Entries ?? []);
    }

    private sealed class ParsDocument
    {
        public List<BranchCheckpoint> Entries { get; set; } = [];
    }
}
