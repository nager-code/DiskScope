using System.Text.Json;

namespace DiskScope.Services;

/// <summary>Keeps the settings as JSON in the user profile.</summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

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
            File.WriteAllText(temp, JsonSerializer.Serialize(Current, Json));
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
            if (File.Exists(file) && JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file), Json) is { } settings)
            {
                settings.Folders = settings.Folders?.Where(f => !string.IsNullOrWhiteSpace(f)).ToList() ?? [];
                return settings;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Damaged settings: carry on with the defaults
        }
        return new AppSettings();
    }
}
