using System.Text.Json;

namespace Installo.Studio.Documents;

/// <summary>The list of recently opened projects, newest first, stored as JSON.</summary>
internal sealed class RecentFiles
{
    /// <summary>Maximum number of entries kept.</summary>
    public const int MaxEntries = 10;

    private readonly string _file;
    private List<string> _items;

    /// <summary>Loads the list from <paramref name="file"/> (an unreadable file gives an empty list).</summary>
    public RecentFiles(string file)
    {
        _file = file;
        _items = Load(file);
    }

    /// <summary>The default location, <c>%LOCALAPPDATA%\Installo\Studio\recent.json</c>.</summary>
    public static string DefaultFile =>
        Path.Combine(StudioPaths.DataFolder, "recent.json");

    /// <summary>The entries, newest first.</summary>
    public IReadOnlyList<string> Items => _items;

    /// <summary>Moves a path to the top (case-insensitive) and saves.</summary>
    public void Add(string path)
    {
        string full = Path.GetFullPath(path);
        _items.RemoveAll(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase));
        _items.Insert(0, full);
        if (_items.Count > MaxEntries)
        {
            _items.RemoveRange(MaxEntries, _items.Count - MaxEntries);
        }

        Save();
    }

    /// <summary>Removes one entry and saves.</summary>
    public void Remove(string path)
    {
        _items.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        Save();
    }

    /// <summary>Empties the list and saves.</summary>
    public void Clear()
    {
        _items.Clear();
        Save();
    }

    private static List<string> Load(string file)
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<List<string>>(File.ReadAllText(file)) ?? [] : [];
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(_items));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The recent list is a convenience; losing it must not stop the app.
        }
    }
}
