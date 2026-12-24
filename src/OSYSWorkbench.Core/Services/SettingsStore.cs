using System.Text.Json;
using OSYSWorkbench.Core.Models;

namespace OSYSWorkbench.Core.Services;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public SettingsStore()
        : this(DefaultFilePath())
    {
    }

    public SettingsStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = Path.GetFullPath(filePath);
    }

    public string FilePath { get; }

    public static string DefaultFilePath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OSYSWorkbench",
        "settings.json");

    public WorkbenchSettings Load()
    {
        if (!File.Exists(FilePath))
        {
            return new WorkbenchSettings();
        }

        string json = File.ReadAllText(FilePath);
        if (string.IsNullOrWhiteSpace(json))
        {
            return new WorkbenchSettings();
        }

        WorkbenchSettings settings = JsonSerializer.Deserialize<WorkbenchSettings>(json, JsonOptions) ?? new WorkbenchSettings();
        if (settings.DefaultConfiguration is not ("Debug" or "Release"))
        {
            settings.DefaultConfiguration = "Release";
        }

        if (settings.RefreshSeconds < 1)
        {
            settings.RefreshSeconds = 3;
        }

        return settings;
    }

    public void Save(WorkbenchSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        string? directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string temporary = Path.Combine(
            directory ?? Path.GetTempPath(),
            $".{Path.GetFileName(FilePath)}.{Guid.NewGuid():N}.tmp");
        File.WriteAllText(temporary, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(temporary, FilePath, overwrite: true);
    }
}
