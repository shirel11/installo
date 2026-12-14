using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>INI file edits (<c>iniFiles:</c> in the YAML file).</summary>
/// <remarks>
/// Standard IniFile table (actions 0 create or update, 1 create only when missing, 3 add a tag) and RemoveIniFile table (2 remove the line,
/// 4 remove a tag), processed by the WriteIniValues and RemoveIniValues standard actions. A write entry also gets a RemoveIniFile row
/// (unless <c>removeOnUninstall: false</c>) so the line or tag leaves the file again on uninstall; RemoveIniValues runs before
/// WriteIniValues, and RemoveExistingProducts runs before InstallInitialize, so an upgrade or repair still ends with the line present.
/// One component per INI file (and feature) holds the rows. Its key path is a registry value (HKCU for files in the user profile, otherwise
/// the hive of the package scope), because the INI file itself is not installed by the package and may be changed by anyone.
/// </remarks>
internal sealed partial class PackagePlanner
{
    private readonly Dictionary<string, string> _iniDirectories = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ShortNameGenerator> _iniShortNames = new(StringComparer.OrdinalIgnoreCase);

    private static string IniFolderDirectory(IniFolder folder) => folder switch
    {
        IniFolder.CommonAppData => "CommonAppDataFolder",
        IniFolder.AppData => "AppDataFolder",
        IniFolder.LocalAppData => "LocalAppDataFolder",
        IniFolder.Windows => "WindowsFolder",
        _ => "INSTALLDIR",
    };

    private void BuildIniFiles()
    {
        if (_project.IniFiles.Count == 0)
        {
            return;
        }

        var groups = _project.IniFiles
            .Select(e => (Edit: e, Path: e.File.Replace('/', '\\').Trim('\\'), Feature: ResolveFeature(e.Feature, $"The INI entry '{e.Key}' of '{e.File}'")))
            .Where(e => e.Feature is not null && CheckIniEntry(e.Edit))
            .GroupBy(e => (e.Edit.Folder, Path: e.Path.ToLowerInvariant(), e.Feature))
            .OrderBy(g => g.Key.Folder).ThenBy(g => g.Key.Path, StringComparer.Ordinal).ThenBy(g => g.Key.Feature, StringComparer.Ordinal);

        var warned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            var first = group.First();
            var folder = first.Edit.Folder;
            WarnAboutIniFolder(folder, first.Edit.File, warned);

            var userProfile = folder is IniFolder.AppData or IniFolder.LocalAppData || (folder == IniFolder.InstallDir && _layout.InUserProfile);
            var segments = first.Path.Split('\\');
            var fileName = segments[^1];
            var created = new List<string>();
            var directory = IniDirectory(folder, segments[..^1], created);
            var componentId = Claim(_componentIds, $"c_ini_{folder}_{first.Path}");

            var keyId = Claim(_otherIds, "reg_" + componentId);
            var root = userProfile ? 1 : ShellRoot;
            _rows.Add(MsiTables.Registry, keyId, root, UserKey, componentId, "#1", componentId);
            _rows.Add(MsiTables.Component, componentId, ComponentGuid($"ini|{folder}|{first.Path}"), directory, ComponentAttributes(true), null, keyId);
            _rows.Add(MsiTables.FeatureComponents, group.Key.Feature, componentId);

            if (!_iniShortNames.TryGetValue(directory, out var generator))
            {
                _iniShortNames[directory] = generator = new ShortNameGenerator();
            }

            var msiName = Fit(generator.Add(fileName), 255, $"The INI file name '{fileName}'");
            foreach (var (edit, _, _) in group)
            {
                var hint = $"{folder}_{first.Path}_{edit.Section}_{edit.Key}";
                var isTag = edit.Action is IniAction.AddTag or IniAction.RemoveTag;
                if (edit.Action is IniAction.Remove or IniAction.RemoveTag)
                {
                    AddRemoveIni(hint, msiName, directory, edit, edit.Action == IniAction.Remove ? 2 : 4, edit.Value, componentId);
                    continue;
                }

                var action = edit.Action switch { IniAction.Set => 0, IniAction.AddLine => 1, _ => 3 };
                _rows.Add(MsiTables.IniFile, Claim(_otherIds, "ini_" + hint), msiName, directory, edit.Section, edit.Key, edit.Value, action, componentId);
                if (edit.RemoveOnUninstall)
                {
                    AddRemoveIni(hint, msiName, directory, edit, isTag ? 4 : 2, isTag ? edit.Value : null, componentId);
                }
            }

            if (userProfile)
            {
                // ICE64: folders this package creates below the user profile are removed again when empty.
                foreach (var id in created)
                {
                    AddRemoveFolder(id, componentId);
                }
            }
        }
    }

    private void AddRemoveIni(string hint, string fileName, string directory, IniEditSpec edit, int action, string? value, string componentId) =>
        _rows.Add(MsiTables.RemoveIniFile, Claim(_otherIds, "rmini_" + hint), fileName, directory, edit.Section, edit.Key, value, action, componentId);

    private bool CheckIniEntry(IniEditSpec edit)
    {
        var ok = true;
        foreach (var (name, text, max) in new[] { ("section", edit.Section, 96), ("key", edit.Key, 128), ("value", edit.Value ?? "", 255) })
        {
            if (text.Length > max)
            {
                Report(Severity.Error, IniEventLogCodes.IniValueTooLong,
                    $"The INI {name} '{text}' of '{edit.File}' is longer than the {max} characters the installer allows.");
                ok = false;
            }
        }

        return ok;
    }

    private void WarnAboutIniFolder(IniFolder folder, string file, ISet<string> warned)
    {
        if (!warned.Add($"{folder}|{file.ToLowerInvariant()}"))
        {
            return;
        }

        if (folder == IniFolder.Windows)
        {
            Report(Severity.Warning, IniEventLogCodes.IniInWindowsFolder,
                $"The INI file '{file}' is in the Windows folder, which every program on the machine shares. Prefer a file in the install folder or in ProgramData (commonAppData).");
        }

        if (_project.Scope == InstallScope.PerUser && folder is IniFolder.Windows or IniFolder.CommonAppData)
        {
            Report(Severity.Warning, IniEventLogCodes.IniFolderScope,
                $"The INI file '{file}' is in a machine folder ({FolderText(folder)}), which needs administrator rights, but the package is per-user.");
        }
        else if (_project.Scope == InstallScope.PerMachine && folder is IniFolder.AppData or IniFolder.LocalAppData)
        {
            Report(Severity.Warning, IniEventLogCodes.IniFolderScope,
                $"The INI file '{file}' is in the profile of the account that runs the installer ({FolderText(folder)}); in a per-machine package that is usually an administrator, not the user of the product.");
        }
    }

    private static string FolderText(IniFolder folder) => char.ToLowerInvariant(folder.ToString()[0]) + folder.ToString()[1..];

    /// <summary>Directory row for the folder of an INI file: a standard folder or INSTALLDIR plus any subfolders (created once, listed in <paramref name="created"/>).</summary>
    private string IniDirectory(IniFolder folder, IReadOnlyList<string> segments, List<string> created)
    {
        var parent = folder == IniFolder.InstallDir ? "INSTALLDIR" : EnsureStandardFolder(IniFolderDirectory(folder));
        foreach (var segment in segments)
        {
            var cacheKey = parent + "\\" + segment;
            if (!_iniDirectories.TryGetValue(cacheKey, out var id))
            {
                id = Claim(_dirIds, "dir_ini_" + segment);
                _rows.Add(MsiTables.Directory, id, parent, new ShortNameGenerator().Add(segment));
                _iniDirectories[cacheKey] = id;
                created.Add(id);
            }

            parent = id;
        }

        return parent;
    }
}
