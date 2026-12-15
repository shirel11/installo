using System.Text.Json;

namespace Installo.Studio.Documents;

/// <summary>The user settings of the desktop Studio, stored as JSON next to the recent list.</summary>
internal sealed class StudioSettings
{
    private readonly string _file;

    /// <summary>Loads the settings from <paramref name="file"/> (a missing or unreadable file gives the defaults).</summary>
    public StudioSettings(string file)
    {
        _file = file;
        try
        {
            if (File.Exists(file) && JsonSerializer.Deserialize<Data>(File.ReadAllText(file)) is { } data)
            {
                AutoSave = data.AutoSave;
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // Defaults are fine.
        }
    }

    /// <summary>The default location, <c>%LOCALAPPDATA%\Installo\Studio\settings.json</c>.</summary>
    public static string DefaultFile => Path.Combine(StudioPaths.DataFolder, "settings.json");

    /// <summary>Save the project file shortly after every change. On by default.</summary>
    public bool AutoSave { get; private set; } = true;

    /// <summary>Changes <see cref="AutoSave"/> and saves the settings.</summary>
    public void SetAutoSave(bool value)
    {
        AutoSave = value;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(new Data { AutoSave = value }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A setting that is not remembered must not stop the app.
        }
    }

    private sealed class Data
    {
        public bool AutoSave { get; set; } = true;
    }
}
