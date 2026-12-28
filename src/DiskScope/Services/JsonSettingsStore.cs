using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiskScope.Services;

/// <summary>Keeps the settings as JSON in the user profile.</summary>
public sealed partial class JsonSettingsStore : ISettingsStore
{
    private readonly string _file;

    public JsonSettingsStore() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "DiskScope", "settings.json"))
    {
    }

    public JsonSettingsStore(string file)
    {
        _file = file;
        Current = Load(file);
    }

    public AppSettings Current { get; }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temp = _file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Current, JsonContext.Default.AppSettings));
            File.Move(temp, _file, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not critical
        }
    }

    private static AppSettings Load(string file)
    {
        try
        {
            if (File.Exists(file) && JsonSerializer.Deserialize(File.ReadAllText(file), JsonContext.Default.AppSettings) is { } settings)
            {
                settings.Folders = settings.Folders?.Where(f => !string.IsNullOrWhiteSpace(f)).ToList() ?? [];
                settings.FolderColumns = settings.FolderColumns?.Where(c => c is not null).ToList() ?? [];
                return settings;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Damaged settings: carry on with the defaults
        }
        return new AppSettings();
    }

    /// <summary>The code for reading and writing is made at build time. Trimming would remove what reflection needs.</summary>
    [JsonSourceGenerationOptions(WriteIndented = true)]
    [JsonSerializable(typeof(AppSettings))]
    private sealed partial class JsonContext : JsonSerializerContext;
}
