using System.Globalization;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Msi;

namespace Installo.Core.Lint;

/// <summary>
/// Compares a new MSI with the previously released one and reports changes that break upgrade, repair or uninstall
/// in the field. Every diagnostic says why the change matters and how to fix it.
/// </summary>
public static class UpgradeGuard
{
    private const string RemoveExisting = "RemoveExistingProducts";

    /// <summary>Property written for <c>upgrade.replace: changed</c> (same text as <c>PackagePlanner.ReplaceChangedProperty</c>): the late RemoveExistingProducts is intended.</summary>
    private const string ReplaceChangedProperty = "INSTALLO_REPLACE_CHANGED";

    /// <summary>Compares <paramref name="currentMsi"/> (the new build) against <paramref name="previousMsi"/> (the released one).</summary>
    /// <param name="previousMsi">The released MSI.</param>
    /// <param name="currentMsi">The new build.</param>
    /// <param name="minorUpgrade">
    /// True when the project has a fixed <c>product.productCode</c> (minor upgrade or patch). The same ProductCode is then expected
    /// instead of an error, the major upgrade sequence checks are skipped, and the Windows Installer rules that need a new
    /// ProductCode (another .msi file name, a removed component) are checked.
    /// </param>
    public static IReadOnlyList<Diagnostic> Compare(string previousMsi, string currentMsi, bool minorUpgrade = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(previousMsi);
        ArgumentException.ThrowIfNullOrWhiteSpace(currentMsi);

        MsiSnapshot previous, current;
        try
        {
            previous = MsiSnapshot.Load(previousMsi);
            current = MsiSnapshot.Load(currentMsi);
        }
        catch (MsiException ex)
        {
            return [new Diagnostic(UpgradeCodes.Unreadable, Severity.Error, $"An MSI could not be read for the upgrade comparison: {ex.Message}")];
        }

        var found = new List<Diagnostic>();
        CheckIdentity(previous, current, found, minorUpgrade);
        CheckPlatformAndScope(previous, current, found);
        CheckComponents(previous, current, found);
        CheckFiles(previous, current, found, minorUpgrade);
        CheckLayout(previous, current, found);
        if (minorUpgrade)
        {
            CheckMinorUpgradeRules(previous, current, found);
        }
        else
        {
            CheckUpgradeSequence(previous, current, found);
        }

        return found;
    }

    private static void Add(List<Diagnostic> list, string code, Severity severity, string message) =>
        list.Add(new Diagnostic(code, severity, message));

    private static void CheckIdentity(MsiSnapshot prev, MsiSnapshot cur, List<Diagnostic> found, bool minorUpgrade)
    {
        if (!SameGuid(prev.Prop("UpgradeCode"), cur.Prop("UpgradeCode")))
        {
            Add(found, UpgradeCodes.UpgradeCodeChanged, Severity.Error,
                $"The UpgradeCode changed from {prev.Prop("UpgradeCode")} to {cur.Prop("UpgradeCode")}. Windows Installer finds older versions through the UpgradeCode, so existing installs will never be upgraded and both products will sit side by side. Restore the original UpgradeCode, it must stay the same for the life of the product.");
        }

        var prevText = prev.Prop("ProductVersion");
        var curText = cur.Prop("ProductVersion");
        var versionChanged = !string.Equals(prevText, curText, StringComparison.Ordinal);
        var prevOk = MsiVersion.TryParse(prevText, out var pv, out var pe);
        var curOk = MsiVersion.TryParse(curText, out var cv, out var ce);
        if (!prevOk || !curOk)
        {
            Add(found, UpgradeCodes.VersionNotIncreased, Severity.Error,
                $"The ProductVersion could not be compared ('{prevText}' to '{curText}'): {(prevOk ? ce : pe)}");
        }
        else
        {
            var order = cv.CompareForUpgrade(pv);
            if (order < 0)
            {
                Add(found, UpgradeCodes.VersionNotIncreased, Severity.Error,
                    $"The version went down from {pv} to {cv}. A major upgrade only replaces older versions, so customers with {pv} will be blocked or left on the old product. Use a version higher than {pv} in the first three fields.");
            }
            else if (order == 0 && pv.Revision != cv.Revision)
            {
                Add(found, UpgradeCodes.RevisionOnlyChange, Severity.Error,
                    $"Only the 4th version field changed ({pv} to {cv}). Windows Installer ignores the 4th field when comparing versions, so {cv} is the same version as {pv} and will not upgrade it. Increase the major, minor or build field.");
            }
            else if (order == 0)
            {
                Add(found, UpgradeCodes.VersionNotIncreased, Severity.Error,
                    $"The version {cv} is the same as the previous release. Windows Installer only upgrades older versions, so installs of {pv} will not be upgraded. Increase the major, minor or build field.");
            }
        }

        if (versionChanged && !minorUpgrade && SameGuid(prev.Prop("ProductCode"), cur.Prop("ProductCode")))
        {
            Add(found, UpgradeCodes.ProductCodeUnchanged, Severity.Error,
                $"The ProductCode {cur.Prop("ProductCode")} is the same in both versions although the version changed. A major upgrade needs a new ProductCode for every version, otherwise Windows Installer treats the new package as a repair of the installed product. Generate a new ProductCode for each released version.");
        }

        if (!string.IsNullOrEmpty(prev.PackageCode) && string.Equals(prev.PackageCode, cur.PackageCode, StringComparison.OrdinalIgnoreCase)
            && (versionChanged || Fingerprint(prev) != Fingerprint(cur)))
        {
            Add(found, UpgradeCodes.PackageCodeUnchanged, Severity.Error,
                $"The PackageCode {cur.PackageCode} is identical but the package content differs. Windows Installer caches MSIs by PackageCode, so machines can keep using the cached old package for repair and uninstall, and patching breaks. Give every build with different content a new PackageCode.");
        }
    }

    private static void CheckPlatformAndScope(MsiSnapshot prev, MsiSnapshot cur, List<Diagnostic> found)
    {
        if (!prev.Platform.Equals(cur.Platform, StringComparison.Ordinal))
        {
            Add(found, UpgradeCodes.PlatformChanged, Severity.Warning,
                $"The platform changed from {prev.Platform} to {cur.Platform}. A different platform is a different package line: components get new GUIDs and the folders differ, so the old files may be left behind. Keep one MSI per platform and keep upgrading each platform from its own previous release.");
        }

        var (prevScope, curScope) = (Scope(prev), Scope(cur));
        if (!prevScope.Equals(curScope, StringComparison.Ordinal))
        {
            Add(found, UpgradeCodes.ScopeChanged, Severity.Error,
                $"The install scope changed from '{prevScope}' to '{curScope}' (ALLUSERS, MSIINSTALLPERUSER and the elevation bit of the summary WordCount). A per-machine install is not seen by a per-user upgrade and the other way round, so the old product is not removed and two copies end up installed. Keep the scope of the first release.");
        }
    }

    private static string Scope(MsiSnapshot s)
    {
        var allUsers = s.Prop("ALLUSERS");
        var perUser = s.Prop("MSIINSTALLPERUSER");
        var noElevation = (s.WordCount & 8) != 0;
        return $"ALLUSERS={(allUsers.Length == 0 ? "(none)" : allUsers)}, MSIINSTALLPERUSER={(perUser.Length == 0 ? "(none)" : perUser)}, elevation={(noElevation ? "not required" : "required")}";
    }

    private static void CheckComponents(MsiSnapshot prev, MsiSnapshot cur, List<Diagnostic> found)
    {
        foreach (var snapshot in new[] { cur, prev })
        {
            foreach (var group in snapshot.Components.Where(c => !string.IsNullOrEmpty(c.Guid)).GroupBy(c => c.Guid!, StringComparer.OrdinalIgnoreCase))
            {
                var resources = group.Select(snapshot.KeyResource).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (resources.Count > 1)
                {
                    Add(found, UpgradeCodes.ComponentGuidShared, Severity.Error,
                        $"The component GUID {group.Key} is shared by {resources.Count} different resources ({string.Join(", ", resources)}) in {(snapshot == cur ? "the new" : "the previous")} MSI. Windows Installer counts references per GUID, so removing one resource removes or keeps the other by mistake. Give each component its own GUID.");
                }
            }
        }

        var previousByGuid = prev.Components.Where(c => !string.IsNullOrEmpty(c.Guid))
            .GroupBy(c => c.Guid!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var component in cur.Components.Where(c => !string.IsNullOrEmpty(c.Guid)))
        {
            if (!previousByGuid.TryGetValue(component.Guid!, out var old) || !reported.Add(component.Guid!))
            {
                continue;
            }

            var (oldKey, newKey) = (prev.KeyResource(old), cur.KeyResource(component));
            if (!oldKey.Equals(newKey, StringComparison.OrdinalIgnoreCase))
            {
                Add(found, UpgradeCodes.ComponentKeyPathChanged, Severity.Error,
                    $"The component {component.Guid} changed its KeyPath from '{oldKey}' to '{newKey}'. Windows Installer uses the KeyPath to detect the component, so repair and uninstall can no longer find what the old version installed. Keep the KeyPath of an existing component, or give the changed resource a new component GUID.");
            }

            var (oldDir, newDir) = (prev.DirPath(old.Directory), cur.DirPath(component.Directory));
            if (!oldDir.Equals(newDir, StringComparison.OrdinalIgnoreCase))
            {
                Add(found, UpgradeCodes.ComponentDirectoryChanged, Severity.Error,
                    $"The component {component.Guid} moved from '{oldDir}' to '{newDir}'. A component GUID must always install to the same folder, otherwise the old copy is orphaned and uninstall of either version leaves files behind. Keep the folder, or give the moved files a new component GUID.");
            }
        }
    }

    private static void CheckFiles(MsiSnapshot prev, MsiSnapshot cur, List<Diagnostic> found, bool minorUpgrade)
    {
        var oldFiles = ByPath(prev);
        var newFiles = ByPath(cur);
        var early = IsEarly(cur);

        foreach (var (path, now) in newFiles)
        {
            if (!oldFiles.TryGetValue(path, out var was))
            {
                continue;
            }

            var oldGuid = prev.Component(was.Component)?.Guid;
            var newGuid = cur.Component(now.Component)?.Guid;
            if (!string.IsNullOrEmpty(oldGuid) && !string.IsNullOrEmpty(newGuid) && !SameGuid(oldGuid, newGuid))
            {
                var severity = early && !minorUpgrade ? Severity.Warning : Severity.Error;
                var advice = minorUpgrade
                    ? "A minor upgrade or patch keeps the product installed, so a component GUID must not change for a file that stays at the same path. Keep the platform, installDir and the file set 'target' of the baseline, or use 'productCode: auto' and ship a major upgrade."
                    : early
                    ? "RemoveExistingProducts runs before the new files are installed, so the files are removed and reinstalled, which works but can interrupt running programs and resets user changes. Keep the component GUID to avoid this."
                    : "RemoveExistingProducts is not scheduled early (before InstallExecute), so the old component is removed after the new files are written and the file can be deleted. Move RemoveExistingProducts between InstallValidate and InstallInitialize, or keep the component GUID.";
                Add(found, UpgradeCodes.FileComponentGuidChanged, severity,
                    $"The file '{path}' now belongs to a component with a different GUID ({oldGuid} to {newGuid}). {advice}");
            }

            if (ParseFileVersion(now.Version) is { } nv && ParseFileVersion(was.Version) is { } ov)
            {
                var order = nv.CompareTo(ov);
                if (order < 0)
                {
                    Add(found, UpgradeCodes.FileVersionDecreased, Severity.Error,
                        $"The file '{path}' went down from version {was.Version} to {now.Version}. Windows Installer's default file versioning rules keep the higher installed version, so customers keep the old file. Ship a file version higher than {was.Version}.");
                }
                else if (order == 0 && (now.Size != was.Size || (now.Hash is not null && was.Hash is not null && now.Hash != was.Hash)))
                {
                    Add(found, UpgradeCodes.FileChangedSameVersion, Severity.Warning,
                        $"The file '{path}' changed but kept version {now.Version}. Windows Installer replaces a versioned file only when the version is higher, so this file will not be updated on upgraded machines. Bump the file version whenever the content changes.");
                }
            }
        }
    }

    /// <summary>Parses a file version (up to four fields of 0 to 65535) into one comparable number, or null.</summary>
    private static long? ParseFileVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var parts = text.Split('.');
        if (parts.Length > 4)
        {
            return null;
        }

        long value = 0;
        for (var i = 0; i < 4; i++)
        {
            ushort field = 0;
            if (i < parts.Length && !ushort.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out field))
            {
                return null;
            }

            value = (value << 16) | field;
        }

        return value;
    }

    private static Dictionary<string, SnapFile> ByPath(MsiSnapshot snapshot)
    {
        var map = new Dictionary<string, SnapFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in snapshot.Files)
        {
            map[snapshot.FilePath(file)] = file;
        }

        return map;
    }

    private static void CheckLayout(MsiSnapshot prev, MsiSnapshot cur, List<Diagnostic> found)
    {
        var (oldDir, newDir) = (prev.DirPath("INSTALLDIR"), cur.DirPath("INSTALLDIR"));
        if (oldDir.Length > 0 && newDir.Length > 0 && !oldDir.Equals(newDir, StringComparison.OrdinalIgnoreCase))
        {
            Add(found, UpgradeCodes.InstallDirChanged, Severity.Warning,
                $"The default install folder changed from '{oldDir}' to '{newDir}'. The upgrade will move the product to the new folder, which surprises users who customized shortcuts, firewall rules or scripts that point to the old path. Keep the folder, or make sure the move is intended and documented.");
        }

        var removedFeatures = prev.Features.Where(f => !cur.Features.Contains(f)).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (removedFeatures.Count > 0)
        {
            Add(found, UpgradeCodes.FeatureRemoved, Severity.Warning,
                $"Feature(s) {string.Join(", ", removedFeatures.Select(f => $"'{f}'"))} no longer exist (removed or renamed). MigrateFeatureStates matches features by name, so the user's selection is lost and the new feature state falls back to its default. Keep feature ids stable.");
        }

        var removedServices = prev.Services.Where(s => !cur.Services.Contains(s)).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (removedServices.Count > 0)
        {
            Add(found, UpgradeCodes.ServiceChanged, Severity.Warning,
                $"Service(s) {string.Join(", ", removedServices.Select(s => $"'{s}'"))} are no longer installed under that name (removed or renamed). Clients, dependent services and recovery settings refer to the service name, so a rename leaves the old service stopped or orphaned. Keep the service name stable.");
        }
    }

    /// <summary>Windows Installer minor upgrade rules: changes that need a new ProductCode cannot ship with the old one.</summary>
    private static void CheckMinorUpgradeRules(MsiSnapshot prev, MsiSnapshot cur, List<Diagnostic> found)
    {
        if (!SameGuid(prev.Prop("ProductCode"), cur.Prop("ProductCode")))
        {
            Add(found, UpgradeCodes.ProductCodeUnchanged, Severity.Warning,
                $"The project has a fixed 'product.productCode', but the baseline has ProductCode {prev.Prop("ProductCode")} and this build {cur.Prop("ProductCode")}. A minor upgrade or patch only works when both are the same: use the baseline's ProductCode.");
        }

        var (oldName, newName) = (System.IO.Path.GetFileName(prev.Path), System.IO.Path.GetFileName(cur.Path));
        if (oldName.Length > 0 && !oldName.Equals(newName, StringComparison.OrdinalIgnoreCase))
        {
            Add(found, UpgradeCodes.MsiFileNameChanged, Severity.Warning,
                $"The MSI file name changed from '{oldName}' to '{newName}'. Windows Installer requires a new ProductCode when the .msi file name changes (the installed product is found by its cached source name). Keep the same file name for every version, for example with -o.");
        }

        foreach (var component in prev.Components)
        {
            if (cur.Component(component.Id) is null)
            {
                Add(found, UpgradeCodes.ComponentRemovedSameProduct, Severity.Error,
                    $"Component {component.Id} exists in the baseline but not in this build. Windows Installer requires a new ProductCode when a component is removed from an existing feature, and a minor upgrade or patch cannot remove it. Keep the component, or use 'productCode: auto' and ship a major upgrade.");
            }
        }
    }

    private static void CheckUpgradeSequence(MsiSnapshot prev, MsiSnapshot cur, List<Diagnostic> found)
    {
        if (!cur.ExecuteSequence.TryGetValue(RemoveExisting, out var removeAt))
        {
            Add(found, UpgradeCodes.RemoveExistingMissing, Severity.Warning,
                "RemoveExistingProducts is not in the InstallExecuteSequence. Without it the Upgrade table only detects older versions and never removes them, so the old product stays installed next to the new one. Schedule it between InstallValidate and InstallInitialize.");
        }
        else if (cur.ExecuteSequence.TryGetValue("InstallFinalize", out var finalizeAt) && removeAt > finalizeAt && cur.Prop(ReplaceChangedProperty) != "1")
        {
            Add(found, UpgradeCodes.RemoveExistingTooLate, Severity.Warning,
                $"RemoveExistingProducts is scheduled at {removeAt}, after InstallFinalize ({finalizeAt}). The old product is removed after the new one is committed and can delete files and registry values the new version just installed. Schedule it between InstallValidate and InstallInitialize.");
        }
    }

    private static bool IsEarly(MsiSnapshot cur)
    {
        if (!cur.ExecuteSequence.TryGetValue(RemoveExisting, out var removeAt))
        {
            return false;
        }

        var executeAt = cur.ExecuteSequence.GetValueOrDefault("InstallExecute", 6500);
        return removeAt < executeAt;
    }

    private static bool SameGuid(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string Fingerprint(MsiSnapshot s) =>
        string.Join('\n', s.Files.Select(f => $"{s.FilePath(f)}|{f.Size}|{f.Version}|{f.Hash}")
            .Concat(s.Components.Select(c => $"{c.Guid}|{s.KeyResource(c)}"))
            .Order(StringComparer.Ordinal));
}
