using System.Globalization;
using System.Text.RegularExpressions;
using Installo.Core.Bundle;
using Installo.Core.Import.Wix;
using Installo.Core.Model;

namespace Installo.Core.Import.Vdproj;

// Folder tree, files, project outputs, shortcuts, registry, custom actions, prerequisites.
internal sealed partial class VdprojSession
{
    private static readonly string[] ScriptExtensions = [".ps1", ".exe", ".cmd", ".bat"];

    private void ReadFolders(VdNode deployable)
    {
        if (deployable.Child("Folder") is not { } tree)
        {
            return;
        }

        foreach (var top in tree.Children.Where(c => c.RawValue is null))
        {
            var children = top.Child("Folders")?.Children.Where(c => c.RawValue is null).ToList() ?? [];
            // A TARGETDIR root that only holds the real folders: look through it.
            var container = top.Str("DefaultLocation") is not { Length: > 0 }
                && children.Any(c => c.Str("DefaultLocation") is { Length: > 0 } || Classify(c) is VdFolderKind.Desktop or VdFolderKind.ProgramMenu or VdFolderKind.Startup);
            foreach (var node in container ? children : [top])
            {
                AddFolder(node, Classify(node), "");
            }
        }
    }

    private void AddFolder(VdNode node, VdFolderKind kind, string path, bool top = true)
    {
        var name = node.Str("Name") ?? "";
        _folders[node.Id] = new VdFolder(node.Id, name, kind, path, node);
        foreach (var child in node.Child("Folders")?.Children.Where(c => c.RawValue is null) ?? [])
        {
            var childName = child.Str("Name") ?? "";
            AddFolder(child, kind, path.Length == 0 ? childName : path + "\\" + childName, false);
        }
    }

    private static VdFolderKind Classify(VdNode node)
    {
        var name = node.Str("Name") ?? "";
        var property = node.Str("Property") ?? "";
        var guid = node.Name.Split(':')[0].Trim('{', '}').ToUpperInvariant();
        if (name == "#1916" || property.Equals("DesktopFolder", StringComparison.OrdinalIgnoreCase) || name.Contains("Desktop", StringComparison.OrdinalIgnoreCase) || guid == "9EF0B969-E518-4E46-987F-47570745A589")
        {
            return VdFolderKind.Desktop;
        }

        if (name == "#1919" || property.Equals("ProgramMenuFolder", StringComparison.OrdinalIgnoreCase) || name.Contains("Programs Menu", StringComparison.OrdinalIgnoreCase) || guid == "1525181F-901A-416C-8A58-119130FE478E")
        {
            return VdFolderKind.ProgramMenu;
        }

        if (property.Equals("StartupFolder", StringComparison.OrdinalIgnoreCase) || name.Contains("Startup", StringComparison.OrdinalIgnoreCase))
        {
            return VdFolderKind.Startup;
        }

        return name == "#1925" || property.Equals("TARGETDIR", StringComparison.OrdinalIgnoreCase) || name.Contains("Application Folder", StringComparison.OrdinalIgnoreCase)
            || guid == "3C67513D-01DD-4637-8A68-80971EB9504F" || node.Str("DefaultLocation") is { Length: > 0 }
            ? VdFolderKind.App
            : VdFolderKind.Other;
    }

    private string ReadInstallDir(VdNode product, ref Platform platform)
    {
        var app = _folders.Values.FirstOrDefault(f => f.Kind == VdFolderKind.App && f.Path.Length == 0 && f.Node.Str("DefaultLocation") is { Length: > 0 })
            ?? _folders.Values.FirstOrDefault(f => f.Kind == VdFolderKind.App && f.Path.Length == 0);
        var location = app?.Node.Str("DefaultLocation");
        var node = app?.Node.Child("DefaultLocation") ?? app?.Node ?? product;
        if (location is null)
        {
            Approx("Install folder", "The project has no Application Folder with a DefaultLocation; the default install folder was used.", "Set installDir.", node);
            return InstalloProject.DefaultInstallDir;
        }

        var m = Regex.Match(location, @"^\[(?<root>[A-Za-z0-9_]+)\](?:\\)?(?<rest>.*)$");
        var root = m.Success ? m.Groups["root"].Value : "";
        string? mapped = root.ToLowerInvariant() switch
        {
            "programfilesfolder" or "programfiles64folder" or "programfiles" => "[ProgramFiles]",
            "localappdatafolder" => "[LocalAppDataFolder]",
            "appdatafolder" => "[AppDataFolder]",
            "commonappdatafolder" => "[CommonAppDataFolder]",
            "commonfilesfolder" => "[CommonFilesFolder]",
            "commonfiles64folder" => "[CommonFiles64Folder]",
            _ => null,
        };
        if (mapped is null)
        {
            Unmap("Install folder", $"DefaultLocation '{location}' starts with a folder property that Installo does not support.", "Set installDir to a folder below [ProgramFiles] or [LocalAppDataFolder]. The default was written.", node);
            return InstalloProject.DefaultInstallDir;
        }

        if (root.Equals("ProgramFiles64Folder", StringComparison.OrdinalIgnoreCase) && platform == Platform.X86)
        {
            platform = Platform.X64;
            Approx("Platform", "The install folder is under [ProgramFiles64Folder]; platform x64 was used.", null, node);
        }

        var rest = m.Groups["rest"].Value.Trim('\\');
        var dir = mapped + (rest.Length == 0 ? "" : "\\" + rest);
        Mapped("Install folder", $"DefaultLocation '{location}' became installDir '{dir}'.", node);
        return dir;
    }

    private static string FileNameOf(string path) => path[(Math.Max(path.LastIndexOf('\\'), path.LastIndexOf('/')) + 1)..];

    private void ReadFiles(VdNode deployable)
    {
        foreach (var node in deployable.Child("File")?.Children.Where(c => c.RawValue is null) ?? [])
        {
            var source = node.Str("SourcePath") ?? "";
            var name = node.Str("TargetName") is { Length: > 0 } t ? t : FileNameOf(source);
            if (node.Flag("Exclude"))
            {
                Mapped("Files", $"'{name}' is marked Exclude and was left out.", node);
                continue;
            }

            if (source.Length == 0)
            {
                Unmap("Files", $"'{name}' has no SourcePath (a dependency or detected file) and was skipped.", "Make sure the file is part of your publish folder.", node);
                continue;
            }

            if (!_folders.TryGetValue(node.Str("Folder") ?? "", out var folder) || folder.Kind != VdFolderKind.App)
            {
                Unmap("Files", $"'{name}' is installed outside the Application Folder ({(folder is null ? "unknown folder" : folder.Name)}).",
                    "Installo installs below the install folder; use 'registry', 'fonts' or a script for other places.", node);
                continue;
            }

            _installed[node.Id] = new VdInstalled(folder.Path, name);
            if (!name.Equals(FileNameOf(source), StringComparison.OrdinalIgnoreCase))
            {
                Approx("Files", $"'{FileNameOf(source)}' is installed as '{name}' (TargetName); Installo installs files under their source name.", "Rename the file in your build output.", node);
            }

            if (node.Str("Condition") is { Length: > 0 } condition)
            {
                Approx("Files", $"'{name}' has the condition '{condition}', which was dropped.", "Use features.", node);
            }

            var set = new FileSet(ImportSupport.Rebase(source, _dir, options.OutputDirectory), folder.Path.Replace('\\', '/'), []);
            _files.Add(set);
            Mapped("Files", $"'{name}' to '{(folder.Path.Length == 0 ? "[TARGETDIR]" : folder.Path)}' became files source '{set.Source}'.", node);
        }
    }

    private void ReadProjectOutputs(VdNode deployable)
    {
        var published = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in deployable.Child("ProjectOutput")?.Children.Where(c => c.RawValue is null) ?? [])
        {
            var group = node.Str("OutputGroupCanonicalName") is { Length: > 0 } g ? g : "Built";
            var source = node.Str("SourcePath") ?? "";
            var name = node.Str("TargetName") is { Length: > 0 } t ? t : FileNameOf(source);
            if (!_folders.TryGetValue(node.Str("Folder") ?? "", out var folder) || folder.Kind != VdFolderKind.App)
            {
                Unmap("Project output", $"The {group} output of '{name}' is installed outside the Application Folder.", null, node);
                continue;
            }

            if (group is not ("Built" or "Content" or "Satellites" or "LocalizedResourcesOutput"))
            {
                Unmap("Project output", $"The '{group}' output group ({(name.Length == 0 ? "project" : name)}) is not installed by Installo.", "Debug symbols, source and documentation belong in a separate package.", node);
                continue;
            }

            if (name.Length > 0 && group == "Built")
            {
                _installed[node.Id] = new VdInstalled(folder.Path, name);
            }

            var target = folder.Path.Replace('\\', '/');
            if (published.Add(target))
            {
                _files.Add(new FileSet("publish/", target, []));
            }

            Approx("Project output", $"The {(group == "Built" ? "Primary output" : group + " output")} of the project '{(name.Length == 0 ? node.Str("OutputProjectGuid") ?? "?" : name)}' needs a build to exist; the source of the files was set to 'publish/'.",
                "Run 'dotnet publish' (or your build) into the 'publish/' folder next to installo.yaml, or edit 'source:' to point at your publish folder.", node);
        }
    }

    private void ReadShortcuts(VdNode deployable)
    {
        foreach (var node in deployable.Child("Shortcut")?.Children.Where(c => c.RawValue is null) ?? [])
        {
            var name = node.Str("Name") ?? "";
            if (!_folders.TryGetValue(node.Str("Folder") ?? "", out var folder))
            {
                Unmap("Shortcuts", $"Shortcut '{name}' is in an unknown folder.", null, node);
                continue;
            }

            ShortcutLocation? location = folder.Kind switch
            {
                VdFolderKind.Desktop => ShortcutLocation.Desktop,
                VdFolderKind.ProgramMenu => ShortcutLocation.StartMenu,
                VdFolderKind.Startup => ShortcutLocation.Startup,
                _ => null,
            };
            if (location is null)
            {
                Unmap("Shortcuts", $"Shortcut '{name}' is in '{folder.Name}', which is not the start menu, desktop or startup folder.", "Installo shortcuts go to the start menu, desktop or startup folder.", node);
                continue;
            }

            if (!_installed.TryGetValue(node.Str("Target") ?? "", out var target))
            {
                Unmap("Shortcuts", $"Shortcut '{name}' points to '{node.Str("Target")}', which is not an installed file of the Application Folder.", "A shortcut target must be an installed file.", node);
                continue;
            }

            if (folder.Path.Length > 0 && folder.Kind != VdFolderKind.App)
            {
                Approx("Shortcuts", $"Shortcut '{name}' sits in a subfolder ('{folder.Path}'); Installo puts it directly in its own folder.", null, node);
            }

            if (node.Str("Icon") is { Length: > 0 })
            {
                Approx("Shortcuts", $"The custom icon of shortcut '{name}' was not imported.", "The shortcut uses the icon of its target.", node);
            }

            var path = target.Directory.Length == 0 ? target.FileName : target.Directory + "\\" + target.FileName;
            _shortcuts.Add(new ShortcutSpec(name, path, location.Value, node.Str("Arguments") is { Length: > 0 } a ? a : null, node.Str("Description") is { Length: > 0 } d ? d : null));
            Mapped("Shortcuts", $"Shortcut '{name}' ({location}) to '{path}'.", node);
        }
    }

    private void ReadRegistry(VdNode deployable)
    {
        if (deployable.Child("Registry") is not { } reg)
        {
            return;
        }

        foreach (var hive in reg.Children.Where(c => c.RawValue is null))
        {
            var root = hive.Name.ToUpperInvariant() switch
            {
                "HKLM" or "HKEY_LOCAL_MACHINE" => RegistryRoot.Hklm,
                "HKCU" or "HKEY_CURRENT_USER" => RegistryRoot.Hkcu,
                "HKCR" or "HKEY_CLASSES_ROOT" => RegistryRoot.Hkcr,
                "HKU" or "HKEY_USERS" => RegistryRoot.Hku,
                _ => (RegistryRoot?)null,
            };
            if (root is null)
            {
                if (hive.Name != "Keys")
                {
                    Unmap("Registry", $"The registry root '{hive.Name}' is not supported.", null, hive);
                }

                continue;
            }

            foreach (var key in hive.Child("Keys")?.Children.Where(c => c.RawValue is null) ?? [])
            {
                WalkKey(root.Value, key, "");
            }
        }
    }

    private void WalkKey(RegistryRoot root, VdNode key, string parent)
    {
        var path = parent.Length == 0 ? key.Str("Name") ?? "" : parent + "\\" + (key.Str("Name") ?? "");
        foreach (var value in key.Child("Values")?.Children.Where(c => c.RawValue is null) ?? [])
        {
            AddValue(root, path, value);
        }

        foreach (var sub in key.Child("Keys")?.Children.Where(c => c.RawValue is null) ?? [])
        {
            WalkKey(root, sub, path);
        }
    }

    private void AddValue(RegistryRoot root, string path, VdNode value)
    {
        var name = value.Str("Name");
        var raw = value.Str("Value") ?? "";
        var data = raw.Replace("[TARGETDIR]", "[INSTALLDIR]", StringComparison.OrdinalIgnoreCase);
        var type = value.Int("ValueTypes", value.Int("DataType", 1));
        var label = $"{path} value '{(string.IsNullOrEmpty(name) ? "(default)" : name)}'";
        RegistrySpec? spec;
        switch (type)
        {
            case 3:
                if (!uint.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                {
                    Unmap("Registry", $"{label}: the DWORD data '{raw}' is not a number.", null, value);
                    return;
                }

                spec = new RegistrySpec(root, path, string.IsNullOrEmpty(name) ? null : name, number.ToString(CultureInfo.InvariantCulture), RegistryValueType.Dword);
                break;
            case 2:
                var hex = Regex.Replace(raw, @"[\s,]+", "");
                if (!Regex.IsMatch(hex, "^([0-9A-Fa-f]{2})+$"))
                {
                    Unmap("Registry", $"{label}: the binary data is not a list of hex bytes.", null, value);
                    return;
                }

                spec = new RegistrySpec(root, path, string.IsNullOrEmpty(name) ? null : name, hex, RegistryValueType.Binary);
                break;
            default:
                spec = new RegistrySpec(root, path, string.IsNullOrEmpty(name) ? null : name, data, RegistryValueType.String);
                break;
        }

        if (value.Str("Condition") is { Length: > 0 })
        {
            Approx("Registry", $"{label} has a condition that was dropped.", null, value);
        }
        else if (type is not (1 or 2 or 3))
        {
            Approx("Registry", $"{label} has the value type {type}, which was written as a string.", "Check the type.", value);
        }
        else if (raw.Contains("[TARGETDIR]", StringComparison.OrdinalIgnoreCase))
        {
            Approx("Registry", $"{label}: [TARGETDIR] became [INSTALLDIR].", null, value);
        }
        else
        {
            Mapped("Registry", $"{label} ({spec.Type}).", value);
        }

        _registry.Add(spec);
    }

    private void ReadCustomActions(VdNode deployable)
    {
        foreach (var node in deployable.Child("CustomAction")?.Children.Where(c => c.RawValue is null) ?? [])
        {
            var when = node.Int("InstallAction") switch { 1 => "install", 2 => "commit", 4 => "rollback", 8 => "uninstall", _ => "unknown phase" };
            var name = node.Str("Name") ?? node.Id;
            var arguments = node.Str("Arguments") is { Length: > 0 } a ? $" (arguments '{a}')" : "";
            var kind = node.Flag("InstallerClass") ? "an installer class (System.Configuration.Install)" : "a file";
            Unmap("Custom actions", $"Custom action '{name}' runs {kind} at {when}{arguments}.",
                node.Flag("InstallerClass")
                    ? "Installer classes cannot be run by Installo. Move the work into a script ('scripts:') or into your app's first start."
                    : "Install the file with 'files:' and run it from 'scripts:' (.ps1, .exe, .cmd or .bat).", node);
        }
    }

    private void ReadOthers(VdNode root, VdNode deployable)
    {
        foreach (var node in deployable.Child("MergeModule")?.Children.Where(c => c.RawValue is null) ?? [])
        {
            Unmap("Merge modules", $"The merge module '{node.Str("SourcePath") ?? node.Str("Name") ?? node.Id}' was not imported.", "Use the 'mergeModules:' section (see docs/merge-modules.md).", node);
        }

        foreach (var node in deployable.Child("FileType")?.Children.Where(c => c.RawValue is null) ?? [])
        {
            Unmap("File types", $"The file type '{node.Str("Name") ?? node.Id}' ({node.Str("Extensions") ?? "?"}) was not imported.", "Use the 'fileAssociations:' section.", node);
        }

        foreach (var node in root.Descendants().Where(n => n.Name.Equals("LaunchCondition", StringComparison.OrdinalIgnoreCase) && n.RawValue is null).SelectMany(n => n.Children.Where(c => c.RawValue is null)))
        {
            Unmap("Launch conditions", $"The launch condition '{node.Str("Name") ?? node.Id}' ({node.Str("FrameworkVersion") ?? node.Str("Condition") ?? "condition"}) was not imported.",
                "Use 'prerequisites:' (for example dotnet-desktop-8). .NET Framework 4.x ships with Windows 10 and later.", node);
        }

        if (deployable.Child("UserInterface") is { } ui)
        {
            Mapped("User interface", "The dialog sequence (UserInterface) is ignored: Installo uses 'ui.style'.", ui);
        }
    }

    private void ReadPrerequisites(VdNode root)
    {
        foreach (var package in root.Descendants().Where(n => n.Name.Equals("BootstrapperPackage", StringComparison.OrdinalIgnoreCase) && n.RawValue is null).SelectMany(n => n.Children.Where(c => c.RawValue is null)))
        {
            var name = package.Str("Name") ?? package.Id;
            var haystack = (name + " " + package.Str("ProductCode") + " " + package.Id).ToLowerInvariant();
            if (WixSession.MatchCatalog(haystack) is { } id && PrerequisiteCatalog.Default.Find(id) is { } entry)
            {
                if (!_prerequisites.Any(p => p.Id == entry.Id))
                {
                    _prerequisites.Add(new PrerequisiteSpec(entry.Id));
                }

                Mapped("Prerequisites", $"The bootstrapper package '{name}' matches the catalog prerequisite '{entry.Id}' ({entry.DisplayName}).", package);
            }
            else
            {
                Unmap("Prerequisites", $"The bootstrapper package '{name}' is not in the Installo prerequisite catalog.",
                    "Add a custom prerequisite ('prerequisites:' with name and source or url) if it is still needed.", package);
            }
        }
    }
}
