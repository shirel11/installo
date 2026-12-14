using Installo.Core.Build.Permissions;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>Permissions through the <c>MsiLockPermissionsEx</c> table (Windows Installer 5.0).</summary>
/// <remarks>
/// <para>One row per secured object, with an SDDL string from <see cref="SddlBuilder"/> (see its remarks for the rights and trustee mapping).
/// LockObject and Table: a file is <c>File</c> with its file key; a folder is <c>CreateFolder</c> with its Directory id (a CreateFolder row
/// is added, in the component of a file below the folder, or in a new dedicated component when the folder has no files, for example an
/// empty <c>logs</c> folder); a registry key is <c>Registry</c> with the id of a Registry row of that key (a key row with its own component
/// is added when the package does not write that key); a service is <c>ServiceInstall</c> with the id of its row.</para>
/// <para>Warnings: Everyone with full control; Users, Everyone or Authenticated Users able to modify a Program Files folder that
/// contains executables; a service running as LocalSystem from a folder that ordinary users can write to.</para>
/// </remarks>
internal sealed partial class PackagePlanner
{
    private readonly Dictionary<string, string> _registryKeyRows = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _serviceRows = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _folderLocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _userWritablePaths = new(StringComparer.OrdinalIgnoreCase);

    private sealed record LockEntry(string Table, string Object, PermissionTarget Target, bool Container, List<ResolvedGrant> Grants);

    private void BuildPermissions()
    {
        var entries = new SortedDictionary<string, LockEntry>(StringComparer.Ordinal);
        foreach (var permission in _project.Permissions)
        {
            if (!TryResolveGrants(permission, out var grants))
            {
                continue;
            }

            var locked = permission.Target switch
            {
                PermissionTarget.Registry => LockRegistry(permission.Name),
                PermissionTarget.Service => LockService(permission.Name),
                _ => LockPath(permission.Name, grants),
            };
            if (locked is null)
            {
                continue;
            }

            var (table, obj, container) = locked.Value;
            var key = table + "|" + obj;
            if (!entries.TryGetValue(key, out var entry))
            {
                entries[key] = entry = new LockEntry(table, obj, permission.Target, container, []);
            }

            entry.Grants.AddRange(grants);
            WarnAboutGrants(permission, grants);
        }

        foreach (var entry in entries.Values)
        {
            _rows.Add(MsiTables.MsiLockPermissionsEx, Claim(_otherIds, $"perm_{entry.Table}_{entry.Object}"), entry.Object, entry.Table,
                SddlBuilder.Build(entry.Target, entry.Container, entry.Grants), null);
        }

        WarnAboutSystemServices();
    }

    private bool TryResolveGrants(PermissionSpec permission, out List<ResolvedGrant> grants)
    {
        grants = [];
        var allowed = permission.Target == PermissionTarget.Service
            ? new[] { GrantLevel.Read, GrantLevel.StartStop, GrantLevel.Full }
            : [GrantLevel.Read, GrantLevel.Modify, GrantLevel.Full];
        var ok = true;
        if (permission.Grants.Count == 0)
        {
            Report(Severity.Error, BuildCodes.InvalidPermission, $"The permission for '{permission.Name}' has no grants.");
            return false;
        }

        foreach (var (account, text) in permission.Grants.OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var level = SddlBuilder.ParseLevel(text);
            if (level is null || !allowed.Contains(level.Value) || string.IsNullOrWhiteSpace(account))
            {
                var names = permission.Target == PermissionTarget.Service ? "read, start-stop or full" : "read, modify or full";
                Report(Severity.Error, BuildCodes.InvalidPermission, $"The permission '{text}' for '{account}' on '{permission.Name}' is not valid: use {names}.");
                ok = false;
                continue;
            }

            grants.Add(new ResolvedGrant(SddlBuilder.Trustee(account), level.Value));
        }

        return ok;
    }

    private (string Table, string Object, bool Container)? LockService(string name)
    {
        if (_serviceRows.TryGetValue(name.Trim(), out var id))
        {
            return ("ServiceInstall", id, false);
        }

        Report(Severity.Error, BuildCodes.InvalidPermission, $"The permission refers to service '{name}', which the package does not install.");
        return null;
    }

    private (string Table, string Object, bool Container)? LockRegistry(string name)
    {
        var text = name.Trim().Trim('\\');
        var split = text.IndexOf('\\');
        var rootName = split < 0 ? text : text[..split];
        var key = split < 0 ? "" : text[(split + 1)..];
        var root = rootName.ToUpperInvariant() switch
        {
            "HKCR" or "HKEY_CLASSES_ROOT" => 0,
            "HKCU" or "HKEY_CURRENT_USER" => 1,
            "HKLM" or "HKEY_LOCAL_MACHINE" => 2,
            "HKU" or "HKEY_USERS" => 3,
            _ => -2,
        };
        if (root == -2 || key.Length is 0 or > 255)
        {
            Report(Severity.Error, BuildCodes.InvalidPermission, $"The registry permission '{name}' must look like HKLM\\Software\\Acme (HKLM, HKCU, HKCR or HKU, then a key).");
            return null;
        }

        var lookup = $"{root}|{key}";
        if (!_registryKeyRows.TryGetValue(lookup, out var rowId))
        {
            var componentId = Claim(_componentIds, $"c_regkey_{RootName(root)}_{key}");
            rowId = Claim(_otherIds, $"regkey_{RootName(root)}_{key}");
            _rows.Add(MsiTables.Component, componentId, ComponentGuid($"regkey|{root}|{key}"), "INSTALLDIR", ComponentAttributes(true), null, rowId);
            _rows.Add(MsiTables.Registry, rowId, root, key, "+", null, componentId);
            _rows.Add(MsiTables.FeatureComponents, _features[0].Id, componentId);
            _registryKeyRows[lookup] = rowId;
        }

        return ("Registry", rowId, true);
    }

    private (string Table, string Object, bool Container)? LockPath(string name, List<ResolvedGrant> grants)
    {
        var text = name.Trim();
        if (text.StartsWith("[INSTALLDIR]", StringComparison.OrdinalIgnoreCase))
        {
            text = text["[INSTALLDIR]".Length..];
        }

        var relative = Names.NormalizeRelative(text);
        var segments = relative.Length == 0 ? [] : relative.Split('\\');
        if (text.Contains('[') || segments.Any(s => !Names.IsValidSegment(s)))
        {
            Report(Severity.Error, BuildCodes.InvalidPermission,
                $"The permission path '{name}' must be a folder or file below the install folder, for example [INSTALLDIR]logs. Other properties are not supported.");
            return null;
        }

        if (FindFile(relative) is { } file)
        {
            NoteWritable(relative, grants);
            return ("File", file.Key, false);
        }

        var node = EnsureDirectoryNode(segments);
        EnsureFolderLock(node);
        NoteWritable(relative, grants);
        return ("CreateFolder", node.Id, true);
    }

    /// <summary>Finds the folder, or creates it (and missing parents) as new Directory rows below INSTALLDIR.</summary>
    private DirNode EnsureDirectoryNode(string[] segments)
    {
        var node = _root;
        for (var i = 0; i < segments.Length; i++)
        {
            var relPath = string.Join('\\', segments[..(i + 1)]);
            if (!node.Children.TryGetValue(segments[i], out var child))
            {
                child = new DirNode(relPath, segments[i], Claim(_dirIds, "dir_" + relPath.Replace('\\', '_')));
                _rows.Add(MsiTables.Directory, child.Id, node.Id, new ShortNameGenerator().Add(segments[i]));
                node.Children[segments[i]] = child;
                _dirsByPath[relPath] = child;
            }

            node = child;
        }

        return node;
    }

    private void EnsureFolderLock(DirNode node)
    {
        if (!_folderLocks.Add(node.Id))
        {
            return;
        }

        var component = FirstComponent(node);
        if (component is null)
        {
            component = Claim(_componentIds, "c_dir_" + node.RelPath.Replace('\\', '_'));
            var attributes = ComponentAttributes(false);
            string? keyPath = null;
            if (_layout.InUserProfile)
            {
                keyPath = AddUserKeyPath(component);
                attributes |= RegistryKeyPathAttribute;
            }

            _rows.Add(MsiTables.Component, component, ComponentGuid("dir|" + node.RelPath), node.Id, attributes, null, keyPath);
            _rows.Add(MsiTables.FeatureComponents, _features[0].Id, component);
            if (_layout.InUserProfile)
            {
                AddRemoveFolder(node.Id, component);
            }
        }

        _rows.Add(MsiTables.CreateFolder, node.Id, component);
    }

    private void NoteWritable(string relative, List<ResolvedGrant> grants)
    {
        if (grants.Any(g => g.Trustee is "BU" or "WD" or "AU" && g.Level >= GrantLevel.Modify))
        {
            _userWritablePaths.Add(relative);
        }
    }

    private static readonly string[] ExecutableExtensions = [".exe", ".dll", ".com", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".msi", ".sys"];

    private void WarnAboutGrants(PermissionSpec permission, List<ResolvedGrant> grants)
    {
        if (grants.Any(g => g.Trustee == "WD" && g.Level == GrantLevel.Full))
        {
            Report(Severity.Warning, BuildCodes.PermissionEveryoneFull, $"'{permission.Name}' gives Everyone full control. Grant a specific account instead.");
        }

        if (permission.Target != PermissionTarget.Path || _layout.Root is not ("ProgramFilesFolder" or "ProgramFiles64Folder")
            || !grants.Any(g => g.Trustee is "BU" or "WD" or "AU" && g.Level >= GrantLevel.Modify))
        {
            return;
        }

        var text = permission.Name.Trim();
        if (text.StartsWith("[INSTALLDIR]", StringComparison.OrdinalIgnoreCase))
        {
            text = text["[INSTALLDIR]".Length..];
        }

        var relative = Names.NormalizeRelative(text);
        var hasExecutables = FindFile(relative) is { } file
            ? IsExecutable(file.Name)
            : _dirsByPath.TryGetValue(relative, out var node) && ContainsExecutable(node);
        if (hasExecutables)
        {
            Report(Severity.Warning, BuildCodes.PermissionWritableProgramFiles,
                $"'{permission.Name}' under Program Files contains executables and ordinary users can modify it. They could replace programs that run elevated. Keep it read-only for Users and put writable data in a separate folder.");
        }
    }

    private static bool IsExecutable(string fileName) => ExecutableExtensions.Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase);

    private static bool ContainsExecutable(DirNode node) =>
        node.Files.Any(f => IsExecutable(f.Name)) || node.Children.Values.Any(ContainsExecutable);

    private void WarnAboutSystemServices()
    {
        foreach (var service in _project.Services.OrderBy(s => s.Name, StringComparer.Ordinal))
        {
            if (MapAccount(service.Account) is not null || FindFile(service.Executable) is not { } executable)
            {
                continue;
            }

            var writable = _layout.InUserProfile || _userWritablePaths.Any(p =>
                p.Length == 0 || executable.Source.RelPath.Equals(p, StringComparison.OrdinalIgnoreCase)
                || executable.Source.RelPath.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase));
            if (writable)
            {
                Report(Severity.Warning, BuildCodes.PermissionSystemServiceWritable,
                    $"The service '{service.Name}' runs as LocalSystem from a folder that ordinary users can write to. This allows privilege escalation. Run the service as a virtual account (NT SERVICE\\{service.Name}) or make the folder read-only for Users.");
            }
        }
    }
}
