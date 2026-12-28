namespace DiskScope.Services;

public interface ISettingsStore
{
    /// <summary>The settings. After changing them, call <see cref="Save"/>.</summary>
    AppSettings Current { get; }

    void Save();
}
