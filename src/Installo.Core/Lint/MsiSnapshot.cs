using System.Globalization;
using Installo.Core.Msi;

namespace Installo.Core.Lint;

/// <summary>A component row.</summary>
internal sealed record SnapComponent(string Id, string? Guid, string Directory, int Attributes, string? KeyPath);

/// <summary>A file row, with the long file name and the optional MsiFileHash.</summary>
internal sealed record SnapFile(string Key, string Component, string Name, long Size, string? Version, string? Hash);

/// <summary>The upgrade-relevant parts of an MSI, read once into memory.</summary>
internal sealed class MsiSnapshot
{
    private readonly Dictionary<string, (string? Parent, string Name)> _dirs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _registry = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SnapFile> _filesByKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SnapComponent> _componentsById = new(StringComparer.OrdinalIgnoreCase);

    private MsiSnapshot()
    {
    }

    public string Path { get; private init; } = "";
    public string? Template { get; private init; }
    public string? PackageCode { get; private init; }
    public int WordCount { get; private init; }
    public Dictionary<string, string> Properties { get; } = new(StringComparer.Ordinal);
    public List<SnapComponent> Components { get; } = [];
    public List<SnapFile> Files { get; } = [];
    public HashSet<string> Features { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Services { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> ExecuteSequence { get; } = new(StringComparer.Ordinal);

    public string Prop(string name) => Properties.TryGetValue(name, out var v) ? v : "";

    /// <summary>The platform text of the summary Template (the part before the first semicolon, empty means x86).</summary>
    public string Platform
    {
        get
        {
            var text = (Template ?? "").Split(';')[0].Trim();
            return text.Length == 0 || text.Equals("Intel", StringComparison.OrdinalIgnoreCase) ? "x86" : text.ToLowerInvariant();
        }
    }

    /// <summary>The Directory path of a directory id, from the standard root folder down, for example ProgramFiles64Folder\Acme\App.</summary>
    public string DirPath(string id)
    {
        var parts = new Stack<string>();
        string? current = id;
        for (var guard = 0; current is not null && guard < 64; guard++)
        {
            if (!_dirs.TryGetValue(current, out var dir))
            {
                parts.Push(current);
                break;
            }

            if (dir.Parent is null)
            {
                break; // TARGETDIR
            }

            if (dir.Parent.Equals("TARGETDIR", StringComparison.OrdinalIgnoreCase) && dir.Name == ".")
            {
                parts.Push(current); // standard folder such as ProgramFilesFolder
            }
            else if (dir.Name != ".")
            {
                parts.Push(dir.Name);
            }

            current = dir.Parent;
        }

        return string.Join('\\', parts);
    }

    /// <summary>Full target path of a file (directory path plus long file name).</summary>
    public string FilePath(SnapFile file) =>
        _componentsById.TryGetValue(file.Component, out var c) ? DirPath(c.Directory) + "\\" + file.Name : file.Name;

    /// <summary>A stable description of what a component's KeyPath points at (file path, registry value or directory).</summary>
    public string KeyResource(SnapComponent component)
    {
        if (component.KeyPath is null)
        {
            return "dir:" + DirPath(component.Directory);
        }

        if (_filesByKey.TryGetValue(component.KeyPath, out var file))
        {
            return "file:" + FilePath(file);
        }

        return _registry.TryGetValue(component.KeyPath, out var reg) ? "reg:" + reg : "key:" + component.KeyPath;
    }

    public SnapComponent? Component(string id) => _componentsById.GetValueOrDefault(id);

    public static MsiSnapshot Load(string path)
    {
        using var db = MsiDatabase.OpenReadOnly(path);
        var summary = db.SummaryInfo;
        var snapshot = new MsiSnapshot
        {
            Path = path,
            Template = summary.Template,
            PackageCode = summary.RevisionNumber,
            WordCount = summary.WordCount ?? 0,
        };

        foreach (var r in Rows(db, "Property", ["Property", "Value"]))
        {
            snapshot.Properties[r[0]!] = r[1] ?? "";
        }

        foreach (var r in Rows(db, "Directory", ["Directory", "Directory_Parent", "DefaultDir"]))
        {
            snapshot._dirs[r[0]!] = (r[1], LongTargetName(r[2] ?? "."));
        }

        foreach (var r in Rows(db, "Registry", ["Registry", "Root", "Key", "Name"]))
        {
            snapshot._registry[r[0]!] = $"{r[1]}\\{r[2]}\\{r[3]}";
        }

        foreach (var r in Rows(db, "Component", ["Component", "ComponentId", "Directory_", "Attributes", "KeyPath"]))
        {
            var component = new SnapComponent(r[0]!, r[1], r[2] ?? "", ToInt(r[3]), r[4]);
            snapshot.Components.Add(component);
            snapshot._componentsById[component.Id] = component;
        }

        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in Rows(db, "MsiFileHash", ["File_", "HashPart1", "HashPart2", "HashPart3", "HashPart4"]))
        {
            hashes[r[0]!] = string.Join('-', r.Skip(1));
        }

        foreach (var r in Rows(db, "File", ["File", "Component_", "FileName", "FileSize", "Version"]))
        {
            var file = new SnapFile(r[0]!, r[1] ?? "", LongName(r[2] ?? ""), ToInt(r[3]), string.IsNullOrEmpty(r[4]) ? null : r[4], hashes.GetValueOrDefault(r[0]!));
            snapshot.Files.Add(file);
            snapshot._filesByKey[file.Key] = file;
        }

        foreach (var r in Rows(db, "Feature", ["Feature"]))
        {
            snapshot.Features.Add(r[0]!);
        }

        foreach (var r in Rows(db, "ServiceInstall", ["Name"]))
        {
            snapshot.Services.Add(r[0]!);
        }

        foreach (var r in Rows(db, "InstallExecuteSequence", ["Action", "Sequence"]))
        {
            if (int.TryParse(r[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var seq))
            {
                snapshot.ExecuteSequence[r[0]!] = seq;
            }
        }

        return snapshot;
    }

    private static int ToInt(string? text) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

    /// <summary>"short|long" becomes "long"; a "target:source" pair becomes "target".</summary>
    private static string LongName(string text)
    {
        var bar = text.IndexOf('|');
        return bar >= 0 ? text[(bar + 1)..] : text;
    }

    private static string LongTargetName(string defaultDir)
    {
        var colon = defaultDir.IndexOf(':');
        return LongName(colon >= 0 ? defaultDir[..colon] : defaultDir);
    }

    private static List<string?[]> Rows(MsiDatabase db, string table, string[] columns)
    {
        var rows = new List<string?[]>();
        if (!db.TableExists(table))
        {
            return rows;
        }

        var sql = $"SELECT {string.Join(", ", columns.Select(c => $"`{c}`"))} FROM `{table}`";
        foreach (var record in db.Query(sql))
        {
            using (record)
            {
                rows.Add(Enumerable.Range(1, columns.Length).Select(record.GetString).ToArray());
            }
        }

        return rows;
    }
}
