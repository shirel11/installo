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
/// <para>Rights: each account lists simple levels (read, modify, full, start-stop) and/or detailed rights (genericRead, readData, setValue,
/// serviceStart and so on, see <see cref="PermissionRights"/>); the masks are combined per account. A permission with <c>Sddl</c> is written
/// as is: SYSTEM and Administrators are NOT added automatically in raw mode, and it cannot be combined with other permissions on the same object.</para>
/// <para>Warnings: Everyone with full control (INS3032); Users, Everyone or Authenticated Users holding a right that allows tampering
/// (genericAll, genericWrite, writeData, appendData, delete, changePermissions, takeOwnership, modify, full) on a Program Files folder that
/// contains executables (INS3033); a service running as LocalSystem from a folder that ordinary users can write to (INS3034); changePermissions
/// or takeOwnership (or full control) for Users, Everyone or Authenticated Users on any target (INS3035); a protected raw DACL without full
/// control for SYSTEM or Administrators (INS3036). "Users" here means every trustee that is not SYSTEM, Administrators, LocalService,
/// NetworkService or a service SID: Users, Everyone, Authenticated Users, Interactive and any explicit user or group. Raw SDDL is rejected
/// when it contains a property reference, and warned about when it lets such a trustee write, delete or change permissions (INS3039).
/// Config edits, firewall programs and scheduled task commands in a folder that ordinary users can write to get INS3038.</para>
/// </remarks>
internal sealed partial class PackagePlanner
{
    private readonly Dictionary<string, string> _registryKeyRows = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _serviceRows = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _folderLocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _userWritablePaths = new(StringComparer.OrdinalIgnoreCase);

    private sealed record LockEntry(string Table, string Object, PermissionTarget Target, bool Container, List<ResolvedGrant> Grants, string? RawSddl);

    private void BuildPermissions()
    {
        var entries = new SortedDictionary<string, LockEntry>(StringComparer.Ordinal);
        foreach (var permission in _project.Permissions)
        {
            _at = permission;
            if (!TryResolveGrants(permission, out var grants))
            {
                continue;
            }

            if (permission.Sddl is not null)
            {
                if (SddlBuilder.NonAdminWriters(permission.Sddl) is { Count: > 0 } writers)
                {
                    Report(Severity.Warning, BuildCodes.PermissionRawSddlNonAdmin,
                        $"The raw SDDL for '{permission.Name}' lets {string.Join(", ", writers)} write, delete or change permissions. Raw SDDL is not reviewed like grants: only SYSTEM, Administrators or a service should be able to change what privileged code uses.");
                }

                var lockout = SddlBuilder.LockoutRisk(permission.Target, permission.Sddl);
                if (lockout is not null)
                {
                    Report(Severity.Warning, BuildCodes.PermissionRawSddlLockout,
                        $"The raw SDDL for '{permission.Name}' is protected (D:P) and gives no full control to {lockout}. SYSTEM and Administrators are not added in raw mode, so servicing, repair and uninstall may fail.");
                }
            }

            var locked = permission.Target switch
            {
                PermissionTarget.Registry => LockRegistry(permission.Name),
                PermissionTarget.Service => LockService(permission.Name),
                _ => LockPath(permission.Name, grants, permission.Sddl),
            };
            if (locked is null)
            {
                continue;
            }

            var (table, obj, container) = locked.Value;
            var key = table + "|" + obj;
            if (!entries.TryGetValue(key, out var entry))
            {
                entries[key] = entry = new LockEntry(table, obj, permission.Target, container, [], permission.Sddl);
            }
            else if (entry.RawSddl is not null || permission.Sddl is not null)
            {
                Report(Severity.Error, BuildCodes.InvalidPermission,
                    $"The permission for '{permission.Name}' uses raw SDDL, which cannot be combined with another permission on the same object.");
                continue;
            }

            entry.Grants.AddRange(grants);
            WarnAboutGrants(permission, grants);
        }

        _at = null;
        foreach (var entry in entries.Values)
        {
            _rows.Add(MsiTables.MsiLockPermissionsEx, Claim(_otherIds, $"perm_{entry.Table}_{entry.Object}"), entry.Object, entry.Table,
                entry.RawSddl ?? SddlBuilder.Build(entry.Target, entry.Container, entry.Grants), null);
        }

        WarnAboutSystemServices();
        WarnAboutNativeTargets();
    }

    private bool TryResolveGrants(PermissionSpec permission, out List<ResolvedGrant> grants)
    {
        grants = [];
        if (permission.Sddl is not null)
        {
            if (permission.Grants.Count > 0)
            {
                Report(Severity.Error, BuildCodes.InvalidPermission, $"The permission for '{permission.Name}' has both grants and raw SDDL. Use one or the other.");
                return false;
            }

            if (SddlBuilder.ValidateRaw(permission.Sddl) is { } problem)
            {
                Report(Severity.Error, BuildCodes.InvalidPermission, $"The raw SDDL for '{permission.Name}' is not valid: {problem}");
                return false;
            }

            return true;
        }

        var ok = true;
        if (permission.Grants.Count == 0)
        {
            Report(Severity.Error, BuildCodes.InvalidPermission, $"The permission for '{permission.Name}' has no grants.");
            return false;
        }

        foreach (var (account, rights) in permission.Grants.OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var mask = 0u;
            var valid = !string.IsNullOrWhiteSpace(account) && rights.Count > 0;
            if (account.Contains('['))
            {
                Report(Severity.Error, BuildCodes.InvalidPermission,
                    $"The grant account '{account}' on '{permission.Name}' contains '[': property references are not supported in permission accounts (a property value must never decide who gets access).");
                valid = false;
            }

            foreach (var right in rights)
            {
                if (PermissionRights.TryGetMask(permission.Target, right, out var m))
                {
                    mask |= m;
                    continue;
                }

                valid = false;
                Report(Severity.Error, BuildCodes.InvalidPermission,
                    $"The permission '{right}' for '{account}' on '{permission.Name}' is not valid: use {PermissionRights.ValidRights(permission.Target)}.");
            }

            if (!valid)
            {
                ok = false;
                continue;
            }

            grants.Add(new ResolvedGrant(SddlBuilder.Trustee(account), mask));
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

    private (string Table, string Object, bool Container)? LockPath(string name, List<ResolvedGrant> grants, string? rawSddl = null)
    {
        var text = name.Trim();
        if (text.StartsWith("[INSTALLDIR]", StringComparison.OrdinalIgnoreCase))
        {
            text = text["[INSTALLDIR]".Length..];
        }

        // "." (or nothing after [INSTALLDIR]) means the install folder itself.
        var relative = string.Join('\\', Names.NormalizeRelative(text).Split('\\', StringSplitOptions.RemoveEmptyEntries).Where(s => s != "."));
        var segments = relative.Length == 0 ? [] : relative.Split('\\');
        if (text.Contains('[') || segments.Any(s => !Names.IsValidSegment(s)))
        {
            Report(Severity.Error, BuildCodes.InvalidPermission,
                $"The permission path '{name}' must be a folder or file below the install folder, for example [INSTALLDIR]logs. Other properties are not supported.");
            return null;
        }

        if (FindFile(relative) is { } file)
        {
            NoteWritable(relative, grants, rawSddl);
            return ("File", file.Key, false);
        }

        var node = EnsureDirectoryNode(segments);
        EnsureFolderLock(node);
        NoteWritable(relative, grants, rawSddl);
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

    private void NoteWritable(string relative, List<ResolvedGrant> grants, string? rawSddl = null)
    {
        if (grants.Any(g => SddlBuilder.IsNonAdminTrustee(g.Trustee) && PermissionRights.CanTamper(g.Mask))
            || (rawSddl is not null && SddlBuilder.NonAdminWriters(rawSddl).Count > 0))
        {
            _userWritablePaths.Add(relative);
        }
    }

    private static readonly string[] ExecutableExtensions = [".exe", ".dll", ".com", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".msi", ".sys"];

    private void WarnAboutGrants(PermissionSpec permission, List<ResolvedGrant> grants)
    {
        foreach (var grant in grants.Where(g => PermissionRights.IsFull(permission.Target, g.Mask)))
        {
            if (grant.Trustee == "WD")
            {
                Report(Severity.Warning, BuildCodes.PermissionEveryoneFull, $"'{permission.Name}' gives Everyone full control. Grant a specific account instead.");
                break;
            }
        }

        foreach (var grant in grants.Where(g => SddlBuilder.IsNonAdminTrustee(g.Trustee) && PermissionRights.CanChangeSecurity(g.Mask)
            && !(g.Trustee == "WD" && PermissionRights.IsFull(permission.Target, g.Mask))))
        {
            Report(Severity.Warning, BuildCodes.PermissionChangeSecurity,
                $"'{permission.Name}' lets {TrusteeName(grant.Trustee)} change permissions or take ownership. Keep changePermissions and takeOwnership for administrators.");
        }

        if (permission.Target != PermissionTarget.Path || _layout.Root is not ("ProgramFilesFolder" or "ProgramFiles64Folder")
            || !grants.Any(g => SddlBuilder.IsNonAdminTrustee(g.Trustee) && PermissionRights.CanTamper(g.Mask)))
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
                $"'{permission.Name}' under Program Files contains executables and ordinary users can write, delete or change permissions on it. They could replace programs that run elevated. Keep it read-only for Users and put writable data in a separate folder.");
        }
    }

    private static string TrusteeName(string trustee) => trustee switch
    {
        "BU" => "Users",
        "AU" => "Authenticated Users",
        "IU" => "Interactive users",
        "WD" => "Everyone",
        _ => trustee.Trim('<', '>'),
    };

    /// <summary>
    /// Elevated native actions use files from these places: config edits run as SYSTEM and are refused at install time when the folder can be
    /// written by ordinary users; a firewall rule or task points at a program that something privileged starts later;
    /// a script or program setup runs as LocalSystem is refused at install time when ordinary users can change it.
    /// </summary>
    private bool IsUserWritableFolder(string relativePath, out string reason)
    {
        if (_userWritablePaths.Any(p => p.Length == 0 || relativePath.Equals(p, StringComparison.OrdinalIgnoreCase)
            || relativePath.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase)))
        {
            reason = "a permission entry of the project lets ordinary users write there";
            return true;
        }

        if (_layout.InUserProfile)
        {
            reason = "the install folder is inside a user profile";
            return true;
        }

        if (_layout.Root == "CommonAppDataFolder")
        {
            reason = "sub folders of ProgramData inherit write access for Users by default";
            return true;
        }

        reason = "";
        return false;
    }

    private static readonly string[] UserWritableCommandPrefixes =
    [
        "%temp%", "%tmp%", "%localappdata%", "%appdata%", "%userprofile%", "%public%", "%programdata%", "%allusersprofile%", @"c:\users\", @"c:\programdata\", @"c:\windows\temp",
    ];

    private void WarnAboutNativeTargets()
    {
        foreach (var (what, relPath, elevated, runs) in _nativeTargets)
        {
            if (elevated && _project.Scope == InstallScope.PerUser)
            {
                continue;
            }

            if (!IsUserWritableFolder(runs ? relPath : Path.GetDirectoryName(relPath) ?? "", out var reason))
            {
                continue;
            }

            if (runs)
            {
                Report(Severity.Warning, BuildCodes.NativeTargetUserWritable,
                    $"{what} runs as LocalSystem from a place that ordinary users can write to ({reason}). Setup refuses to run it, so the install fails there (an uninstall skips it). Install below Program Files, keep writable data in a separate folder, or run it as the user.");
                continue;
            }

            Report(Severity.Warning, BuildCodes.NativeTargetUserWritable, elevated
                ? $"{what} points into a folder that ordinary users can write to ({reason}). A privileged process could start a file they replaced. Install below Program Files or restrict the folder."
                : $"{what} is in a folder that ordinary users can write to ({reason}). The installer edits config files with elevated rights and refuses to edit a file in such a folder, so the edit will fail at install time. Install below Program Files or restrict the folder to SYSTEM and Administrators.");
        }

        foreach (var (taskPath, command) in _taskCommands)
        {
            var lower = command.ToLowerInvariant();
            if (UserWritableCommandPrefixes.Any(p => lower.StartsWith(p, StringComparison.Ordinal)))
            {
                Report(Severity.Warning, BuildCodes.NativeTargetUserWritable,
                    $"The scheduled task '{taskPath}' runs '{command}', which is in a folder that ordinary users can write to. A privileged task could start a file they replaced. Run it from Program Files.");
            }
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
