using System.Text.RegularExpressions;
using System.Xml.Linq;
using Installo.Core.Model;

namespace Installo.Core.Import.Wix;

// Directory tree: standard folders, the install directory, and install-relative paths.
internal sealed partial class WixSession
{
    private static readonly HashSet<string> StandardFolders = new(StringComparer.Ordinal)
    {
        "TARGETDIR", "ProgramFilesFolder", "ProgramFiles64Folder", "ProgramFiles6432Folder", "CommonFilesFolder", "CommonFiles64Folder",
        "CommonFiles6432Folder", "ProgramMenuFolder", "DesktopFolder", "StartupFolder", "StartMenuFolder", "AppDataFolder",
        "LocalAppDataFolder", "CommonAppDataFolder", "SystemFolder", "System64Folder", "System16Folder", "WindowsFolder", "TempFolder",
        "FontsFolder", "PersonalFolder", "MyPicturesFolder", "FavoritesFolder", "SendToFolder", "TemplateFolder", "AdminToolsFolder",
        "WindowsVolume", "NetHoodFolder", "PrintHoodFolder", "RecentFolder", "ProgramFiles32Folder", "LocalAppDataFolder",
    };

    private static readonly Regex InstallDirId = new(
        @"^(INSTALL(DIR|FOLDER|LOCATION|PATH)|APPLICATION(FOLDER|DIR)|APPDIR|PRODUCTDIR|INSTALL_DIR|TARGETDIR_APP)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private sealed record DirNode(string Id, string? Name, string? ParentId, bool Standard);

    private readonly Dictionary<string, DirNode> _dirs = new(StringComparer.Ordinal);
    private readonly Dictionary<XElement, string> _dirIdOf = new(ReferenceEqualityComparer.Instance);
    private string? _installDirId;
    private string? _installRoot;

    private void IndexDirectories()
    {
        foreach (var e in _docs.SelectMany(d => d.Xml.Root!.Descendants()).Where(e => e.IsAny("Directory", "StandardDirectory")))
        {
            var id = e.A("Id") ?? $"_anonymous{e.Line()}_{_dirIdOf.Count}";
            _dirIdOf[e] = id;
            var parent = e.Ancestors().FirstOrDefault(a => a.IsAny("Directory", "StandardDirectory", "DirectoryRef"));
            var parentId = parent is null ? null : ParentDirectoryId(parent);
            var name = e.A("Name") ?? e.A("ShortName");
            _dirs.TryAdd(id, new DirNode(id, name is null ? null : BindNames().Replace(WixXml.LongName(name), "[$1]"), parentId, e.Is("StandardDirectory") || StandardFolders.Contains(id)));
        }
    }

    private string? ParentDirectoryId(XElement e) => e.Is("DirectoryRef") ? e.A("Id") : _dirIdOf.GetValueOrDefault(e);

    /// <summary>The Directory id a component or Files element installs into, or null when it cannot be found.</summary>
    private string? DirectoryOf(XElement component)
    {
        if (component.A("Directory") is { } direct)
        {
            return direct;
        }

        foreach (var a in component.Ancestors())
        {
            if (a.IsAny("Directory", "StandardDirectory", "DirectoryRef"))
            {
                return ParentDirectoryId(a);
            }

            if (a.Is("ComponentGroup") && a.A("Directory") is { } groupDir)
            {
                return groupDir;
            }
        }

        return null;
    }

    private string DirectoryName(DirNode node)
    {
        var name = node.Name ?? "";
        if (Regex.IsMatch(name, @"^!\(bind\.property\.Manufacturer\)$", RegexOptions.IgnoreCase))
        {
            return _manufacturer;
        }

        if (Regex.IsMatch(name, @"^!\(bind\.property\.ProductName\)$", RegexOptions.IgnoreCase))
        {
            return _name;
        }

        return name;
    }

    /// <summary>Folder names from the standard folder down to the directory, and the standard folder id (null when unknown).</summary>
    private (List<string> Names, string? Standard)? ChainOf(string dirId)
    {
        var names = new List<string>();
        var current = dirId;
        for (var guard = 0; guard < 64; guard++)
        {
            if (!_dirs.TryGetValue(current, out var node))
            {
                return null;
            }

            if (node.Standard)
            {
                names.Reverse();
                return (names, node.Id == "TARGETDIR" ? null : node.Id);
            }

            var name = DirectoryName(node);
            if (name.Length > 0 && name != "." && name != "SourceDir")
            {
                names.Add(name);
            }

            if (node.ParentId is null)
            {
                names.Reverse();
                return (names, null);
            }

            current = node.ParentId;
        }

        return null;
    }

    /// <summary>Folder names between the install directory and a directory, or null when the directory is not below it.</summary>
    private List<string>? RelativeToInstallDir(string? dirId)
    {
        if (dirId is null || _installDirId is null)
        {
            return null;
        }

        var names = new List<string>();
        var current = dirId;
        for (var guard = 0; guard < 64; guard++)
        {
            if (current == _installDirId)
            {
                names.Reverse();
                return names;
            }

            if (!_dirs.TryGetValue(current, out var node) || node.Standard || node.ParentId is null)
            {
                return null;
            }

            var name = DirectoryName(node);
            if (name.Length > 0 && name != ".")
            {
                names.Add(name);
            }

            current = node.ParentId;
        }

        return null;
    }

    /// <summary>Human readable location of a directory for the report, for example <c>[CommonAppDataFolder]\Acme</c>.</summary>
    private string DisplayDirectory(string? dirId)
    {
        if (dirId is null || ChainOf(dirId) is not { } chain)
        {
            return dirId is null ? "(unknown folder)" : $"[{dirId}]";
        }

        var root = chain.Standard is null ? $"[{dirId}]" : $"[{chain.Standard}]";
        return chain.Names.Count == 0 ? root : root + "\\" + string.Join('\\', chain.Names);
    }

    private void ChooseInstallDirectory(Dictionary<string, int> filesByDirectory)
    {
        var subtree = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (dir, count) in filesByDirectory)
        {
            var current = dir;
            for (var guard = 0; guard < 64 && current is not null; guard++)
            {
                subtree[current] = subtree.GetValueOrDefault(current) + count;
                current = _dirs.TryGetValue(current, out var n) ? n.ParentId : null;
            }
        }

        // 1. WixUI_InstallDir names it, 2. a conventional id, 3. the folder every file lives in.
        string? candidate = null;
        var viaUi = All("Property").FirstOrDefault(p => p.A("Id") == "WIXUI_INSTALLDIR")?.A("Value");
        if (viaUi is not null && _dirs.TryGetValue(viaUi, out var uiNode) && !uiNode.Standard)
        {
            candidate = viaUi;
        }

        candidate ??= _dirs.Values.Where(d => !d.Standard && InstallDirId.IsMatch(d.Id))
            .OrderByDescending(d => subtree.GetValueOrDefault(d.Id)).ThenBy(d => d.Id, StringComparer.Ordinal).Select(d => d.Id).FirstOrDefault();
        var guessed = false;
        if (candidate is null)
        {
            candidate = GuessInstallDirectory(subtree, filesByDirectory);
            guessed = candidate is not null;
        }

        if (candidate is null || ChainOf(candidate) is not { Standard: { } standard } chain)
        {
            _installDirId = null;
            _installDir = InstalloProject.DefaultInstallDir;
            if (_product is null && _package is null)
            {
                return;
            }

            Unmap("Install directory", "The install directory could not be determined from the directory tree.",
                "Set 'installDir' in the YAML, for example [ProgramFiles]\\[Manufacturer]\\[ProductName].");
            return;
        }

        _installDirId = candidate;
        _installRoot = standard;
        var root = RootToken(standard);
        if (root is null)
        {
            _installDir = InstalloProject.DefaultInstallDir;
            Unmap("Install directory", $"The install directory is below [{standard}], which Installo cannot use as a root.",
                "Installo installs below [ProgramFiles], [CommonFiles], [AppDataFolder], [LocalAppDataFolder] or [CommonAppDataFolder]. Set 'installDir' in the YAML.");
            return;
        }

        _installDir = chain.Names.Count == 0 ? root : root + "\\" + string.Join('\\', chain.Names);
        var element = _dirs.ContainsKey(candidate) ? All("Directory").FirstOrDefault(d => d.A("Id") == candidate) : null;
        if (guessed)
        {
            Approx("Install directory", $"No directory is named INSTALLFOLDER or INSTALLDIR; '{_installDir}' was chosen because it holds the installed files.",
                "Check 'installDir' in the YAML.", element);
        }
        else
        {
            Mapped("Install directory", $"{DisplayDirectory(candidate)} became installDir '{_installDir}'.", element);
        }
    }

    private string? GuessInstallDirectory(Dictionary<string, int> subtree, Dictionary<string, int> direct)
    {
        var roots = _dirs.Values.Where(d => d.Standard && d.Id is not "TARGETDIR" && subtree.GetValueOrDefault(d.Id) > 0 && RootToken(d.Id) is not null)
            .OrderByDescending(d => subtree.GetValueOrDefault(d.Id)).ThenBy(d => d.Id, StringComparer.Ordinal).ToList();
        if (roots.Count == 0)
        {
            return null;
        }

        var current = roots[0].Id;
        for (var guard = 0; guard < 16; guard++)
        {
            if (direct.GetValueOrDefault(current) > 0)
            {
                break;
            }

            var children = _dirs.Values.Where(d => d.ParentId == current && subtree.GetValueOrDefault(d.Id) > 0).ToList();
            if (children.Count != 1)
            {
                break;
            }

            current = children[0].Id;
        }

        return current;
    }

    private string? RootToken(string standard) => standard switch
    {
        "ProgramFiles64Folder" or "ProgramFiles6432Folder" => "[ProgramFiles]",
        "ProgramFilesFolder" or "ProgramFiles32Folder" => _platform == Platform.X86 ? "[ProgramFiles]" : "[ProgramFilesFolder]",
        "CommonFilesFolder" or "CommonFiles64Folder" or "CommonAppDataFolder" or "LocalAppDataFolder" or "AppDataFolder" => $"[{standard}]",
        "CommonFiles6432Folder" => "[CommonFiles64Folder]",
        _ => null,
    };

    /// <summary>
    /// Turns formatted WiX text that points at an installed item (<c>[#FileId]</c>, <c>[INSTALLFOLDER]bin\App.exe</c>, <c>[BinDir]</c>) into a path
    /// relative to the install directory. Returns null when it points elsewhere.
    /// </summary>
    private string? InstallRelative(string? formatted)
    {
        if (formatted is null)
        {
            return null;
        }

        var match = Regex.Match(formatted.Trim(), @"^\[(?<hash>#?)(?<id>[^\]]+)\](?<rest>.*)$");
        if (!match.Success)
        {
            return null;
        }

        var id = match.Groups["id"].Value;
        var rest = match.Groups["rest"].Value.Replace('/', '\\').TrimStart('\\');
        if (match.Groups["hash"].Length > 0)
        {
            return rest.Length == 0 && _fileById.TryGetValue(id, out var file) ? file.Rel : null;
        }

        var folders = RelativeToInstallDir(id);
        if (folders is null)
        {
            return null;
        }

        var all = folders.Concat(rest.Length == 0 ? [] : [rest]);
        return string.Join('\\', all);
    }
}

internal sealed partial class WixSession
{
    [System.Text.RegularExpressions.GeneratedRegex(@"!\(bind\.Property\.(\w+)\)")]
    private static partial System.Text.RegularExpressions.Regex BindNames();

    [System.Text.RegularExpressions.GeneratedRegex(@"^(\$\([^)]*\)|!\([^)]*\))[\\/]*")]
    private static partial System.Text.RegularExpressions.Regex LeadingVariable();

    /// <summary>File name of a source path, ignoring a leading $(var.X) or !(bindpath.X) folder variable.</summary>
    private static string BaseName(string source) => Path.GetFileName(LeadingVariable().Replace(source.Replace('\\', '/'), ""));
}
