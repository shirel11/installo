using System.Globalization;
using System.Security.Cryptography;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>Package-level tables: features, properties, icons, major upgrade, sequences and media.</summary>
internal sealed partial class PackagePlanner
{
    /// <summary>Property set by FindRelatedProducts for installed versions older than this package.</summary>
    internal const string OlderFoundProperty = "INSTALLO_OLDER_FOUND";

    /// <summary>Property set by FindRelatedProducts for installed versions newer than this package.</summary>
    internal const string NewerFoundProperty = "INSTALLO_NEWER_FOUND";

    private static readonly HashSet<string> TableDependentActions = new(StringComparer.Ordinal)
    {
        "AppSearch", "CCPSearch", "RMCCPSearch", "ValidateProductID", "SetODBCFolders", "UnpublishComponents", "PublishComponents",
        "UnregisterComPlus", "SelfUnregModules", "UnregisterTypeLibraries", "RemoveODBC", "UnregisterFonts", "UnregisterClassInfo",
        "UnregisterExtensionInfo", "UnregisterProgIdInfo", "UnregisterMIMEInfo", "RemoveIniValues", "RemoveDuplicateFiles",
        "MoveFiles", "PatchFiles", "DuplicateFiles", "BindImage", "RegisterClassInfo", "RegisterExtensionInfo", "RegisterProgIdInfo",
        "RegisterMIMEInfo", "WriteIniValues", "RegisterFonts", "InstallODBC", "RegisterTypeLibraries", "SelfRegModules", "RegisterComPlus",
    };

    /// <summary>
    /// Features. A default feature has Level 1 and is installed. Other features get Level 1000 and INSTALLLEVEL stays 1,
    /// so they are off until the user selects them. A required feature is always Level 1 and cannot be removed
    /// (msidbFeatureAttributesUIDisallowAbsent = 16). A nested feature has Feature_Parent set (parents are written before their
    /// children, Display counts in tree order, odd values start expanded). A hidden feature has Display 0 and follows its parent
    /// (msidbFeatureAttributesFollowParent = 2), unless it is a top level feature.
    /// </summary>
    private void BuildFeatures()
    {
        var display = 0;
        foreach (var feature in _features)
        {
            display += 2;
            var level = feature.Default || feature.Required ? 1 : 1000;
            var attributes = (feature.Required ? 16 : 0) | (feature.Hidden && feature.Parent is not null ? 2 : 0);
            _rows.Add(MsiTables.Feature, feature.Id, feature.Parent,
                Fit(Tx(feature.Title), 64, $"The title of feature '{feature.Id}'"),
                feature.Description is null ? null : Fit(Tx(feature.Description), 255, $"The description of feature '{feature.Id}'"),
                feature.Hidden ? 0 : display + (_features.Any(f => f.Parent == feature.Id) ? 1 : 0), level, null, attributes);
        }
    }

    /// <summary>
    /// Major upgrade, always on. FindRelatedProducts (sequence 25, before LaunchConditions at 100) looks for products with the same
    /// UpgradeCode: older ones (VersionMin 0.0.0 inclusive, VersionMax = this version exclusive, or inclusive when same-version
    /// upgrades are allowed) set <see cref="OlderFoundProperty"/> and are migrated and removed; newer ones set
    /// <see cref="NewerFoundProperty"/>. Unless downgrades are allowed they are detect-only and a LaunchCondition blocks the install
    /// (<c>Installed OR ...</c> so uninstall and repair still work). With downgrades allowed the newer product is removed like an older one.
    /// RemoveExistingProducts runs right after InstallValidate (sequence 1410, before InstallInitialize): the old product is
    /// removed first, in its own transaction. With <c>upgrade.replace: changed</c> it runs after InstallFinalize instead
    /// (<see cref="RemoveExistingLateSequence"/>), see <see cref="ReplaceChanged"/>.
    /// Windows Installer compares only the first three version fields, so those are used here.
    /// </summary>
    private void BuildUpgrade()
    {
        if (FixedProductCode)
        {
            // Minor upgrade / patch mode: the ProductCode never changes, so there is no major upgrade to run.
            return;
        }

        var code = DeterministicGuid.ToMsiString(_project.Product.UpgradeCode);
        var version = $"{_version.Major}.{_version.Minor}.{_version.Build}";
        const int migrateFeatures = 1, onlyDetect = 2, minInclusive = 256, maxInclusive = 512;

        var older = migrateFeatures | minInclusive | (_project.Upgrade.AllowSameVersionUpgrade ? maxInclusive : 0);
        _rows.Add(MsiTables.Upgrade, code, "0.0.0", version, null, older, null, OlderFoundProperty);

        if (_project.Upgrade.AllowDowngrade)
        {
            _rows.Add(MsiTables.Upgrade, code, version, null, null, migrateFeatures, null, NewerFoundProperty);
        }
        else
        {
            _rows.Add(MsiTables.Upgrade, code, version, null, null, onlyDetect, null, NewerFoundProperty);
            _rows.Add(MsiTables.LaunchCondition, $"Installed OR NOT {NewerFoundProperty}",
                "A newer version of [ProductName] is already installed. Uninstall it first if you really want to install this older version.");
        }

        _secureProperties.Add(OlderFoundProperty);
        _secureProperties.Add(NewerFoundProperty);
    }

    /// <summary>
    /// Scope (Microsoft docs: ALLUSERS property, MSIINSTALLPERUSER property, Single Package Authoring):
    /// PerMachine sets ALLUSERS=1. PerUser sets neither ALLUSERS nor MSIINSTALLPERUSER: "if ALLUSERS is not set, the
    /// system uses the per-user installation context", even when the installer runs elevated (verified in Windows Sandbox:
    /// the log says "installed per-user", Assignment=0). ALLUSERS=2 must not be used for PerUser: it lets an elevated run switch to per-machine
    /// and MSIINSTALLPERUSER is then ignored. Dual uses single-package authoring: ALLUSERS=2 with MSIINSTALLPERUSER=1
    /// (per-user by default, per-machine only when the user asks for it). PerUser and Dual also set the "no elevation"
    /// bit in the summary word count.
    /// </summary>
    private void BuildProperties(string productCode)
    {
        var product = _project.Product;
        var props = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["ProductCode"] = productCode,
            ["ProductName"] = product.Name,
            ["ProductVersion"] = _version.ToString(),
            ["Manufacturer"] = product.Manufacturer,
            ["ProductLanguage"] = product.Language.ToString(CultureInfo.InvariantCulture),
            ["UpgradeCode"] = DeterministicGuid.ToMsiString(product.UpgradeCode),
            ["INSTALLLEVEL"] = "1",
        };

        if (_project.Scope == InstallScope.PerMachine)
        {
            props["ALLUSERS"] = "1";
        }
        else if (_project.Scope == InstallScope.Dual)
        {
            props["ALLUSERS"] = "2";
            props["MSIINSTALLPERUSER"] = "1";
        }

        if (_productIconId is not null)
        {
            props["ARPPRODUCTICON"] = _productIconId;
        }

        if (!string.IsNullOrWhiteSpace(product.HelpUrl))
        {
            props["ARPHELPLINK"] = product.HelpUrl;
        }

        if (!string.IsNullOrWhiteSpace(product.SupportUrl))
        {
            props["ARPURLINFOABOUT"] = product.SupportUrl;
        }

        if (!string.IsNullOrWhiteSpace(product.Description))
        {
            props["ARPCOMMENTS"] = product.Description;
        }

        foreach (var (name, value) in _project.Properties)
        {
            if (value.Length > 0)
            {
                props[name] = value;
                _secureProperties.Add(name);
            }
        }

        foreach (var (name, value) in _generatedProperties)
        {
            props[name] = value;
        }

        if (ReplaceChanged)
        {
            props[ReplaceChangedProperty] = "1"; // read by the Upgrade Guard: the late RemoveExistingProducts is deliberate

            // The new version is installed over the old one, which is a fresh install for Windows Installer. With the default
            // file versioning a versioned file with the SAME version as the installed one is skipped even when its content
            // differs, so a rebuilt binary would be silently kept. "e" also replaces equal versions (and missing files).
            // Unversioned files are unaffected: Windows Installer replaces an unmodified one whose hash differs and keeps one
            // the user edited. Verified in Windows Sandbox. Trade-off: unchanged versioned files are rewritten.
            props["REINSTALLMODE"] = ReplaceChangedReinstallMode;
        }

        if (_secureProperties.Count > 0)
        {
            props["SecureCustomProperties"] = string.Join(';', _secureProperties);
        }

        if (_hiddenProperties.Count > 0)
        {
            props["MsiHiddenProperties"] = string.Join(';', _hiddenProperties);
        }

        foreach (var (name, value) in props)
        {
            _rows.Add(MsiTables.Property, name, value);
        }
    }

    /// <summary>Returns the Icon table name for an icon file, registering it. Null (after an error) when the file is not usable.</summary>
    private string? RegisterIcon(string path, string what)
    {
        var full = Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(_project.ProjectDirectory, path));
        var extension = Path.GetExtension(full).ToLowerInvariant();
        if (extension is not (".ico" or ".exe" or ".dll"))
        {
            Report(Severity.Error, BuildCodes.InvalidIcon, $"{what} '{path}' must be a .ico file (or an .exe/.dll that contains icons).");
            return null;
        }

        if (!File.Exists(full))
        {
            Report(Severity.Error, BuildCodes.InvalidIcon, $"{what} '{path}' was not found (looked for '{full}'). Paths are relative to the YAML file.");
            return null;
        }

        string digest;
        try
        {
            using var stream = File.OpenRead(full);
            digest = Convert.ToHexString(SHA256.HashData(stream))[..8];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Report(Severity.Error, BuildCodes.InvalidIcon, $"{what} '{path}' could not be read: {ex.Message}");
            return null;
        }

        var id = "Icon" + digest + extension;
        _icons[id] = full;
        return id;
    }

    private void RegisterProductIcon()
    {
        if (!string.IsNullOrWhiteSpace(_project.Product.Icon))
        {
            _productIconId = RegisterIcon(_project.Product.Icon, "product.icon");
        }
    }

    private void BuildIconRows()
    {
        foreach (var (id, path) in _icons)
        {
            _rows.Add(MsiTables.Icon, id, new FileInfo(path));
        }
    }

    private void BuildMedia() =>
        _rows.Add(MsiTables.Media, 1, LastSequence, null, "#" + PackagePlan.CabinetStreamName, null, null);

    /// <summary>
    /// Sequence tables. Only standard actions whose tables the package actually uses are listed; dialog actions are left
    /// to the UI builder. The upgrade actions are added: FindRelatedProducts, MigrateFeatureStates (after CostFinalize) and,
    /// in the execute sequence, RemoveExistingProducts between InstallValidate and InstallInitialize.
    /// </summary>
    private const string SetArpLocationAction = "InstalloSetArpLocation";

    private void BuildSequences()
    {
        // A fixed ProductCode is a minor upgrade: no FindRelatedProducts or MigrateFeatureStates.
        var upgradeCommon = FixedProductCode
            ? new List<StandardAction>()
            : [new StandardAction("FindRelatedProducts", 25), new StandardAction("MigrateFeatureStates", 1200)];
        if (FixedProductCode && _requirementRelatedNeeded)
        {
            upgradeCommon.Add(new StandardAction("FindRelatedProducts", 25)); // for requirements.installed entries found by product
        }

        if (_iisSearchNeeded || _requirementSearchNeeded)
        {
            upgradeCommon.Add(new StandardAction("AppSearch", 50)); // before LaunchConditions (100): finds the IIS version
        }

        var removeExistingAt = ReplaceChanged ? RemoveExistingLateSequence : RemoveExistingEarlySequence;
        var execExtras = (FixedProductCode ? upgradeCommon : upgradeCommon.Append(new StandardAction("RemoveExistingProducts", removeExistingAt))).ToList();
        if (_rows.Has(MsiTables.MsiServiceConfig) || _rows.Has(MsiTables.MsiServiceConfigFailureActions))
        {
            execExtras.Add(new StandardAction("MsiConfigureServices", 5850, "VersionNT"));
        }

        // ARPINSTALLLOCATION fills "InstallLocation" of the Add/Remove Programs entry. A type 51 action (property set from
        // a formatted string) right after CostFinalize, when INSTALLDIR is final, in the execute sequence only: it also
        // runs on the server in UI installs, where it sees the folder the user picked.
        if (_project.Module is null)
        {
            _rows.Add(MsiTables.CustomAction, SetArpLocationAction, 51, "ARPINSTALLLOCATION", "[INSTALLDIR]", null);
            execExtras.Add(new StandardAction(SetArpLocationAction, 1010));
        }

        AddSequence(MsiTables.InstallExecuteSequence, StandardActions.InstallExecuteSequence, execExtras);
        AddSequence(MsiTables.InstallUISequence, StandardActions.InstallUISequence, upgradeCommon);
        AddSequence(MsiTables.AdminExecuteSequence, StandardActions.AdminExecuteSequence, []);
        AddSequence(MsiTables.AdminUISequence, StandardActions.AdminUISequence, []);
        AddSequence(MsiTables.AdvtExecuteSequence, StandardActions.AdvtExecuteSequence, []);
    }

    private void AddSequence(TableDefinition table, IReadOnlyList<StandardAction> standard, IEnumerable<StandardAction> extras)
    {
        var actions = new Dictionary<string, StandardAction>(StringComparer.Ordinal);
        foreach (var action in standard.Where(a => IsRelevant(a.Name)).Concat(extras))
        {
            actions[action.Name] = action;
        }

        foreach (var action in actions.Values.OrderBy(a => a.Sequence).ThenBy(a => a.Name, StringComparer.Ordinal))
        {
            _rows.Add(table, action.Name, action.Condition, action.Sequence);
        }
    }

    private bool IsRelevant(string action) => action switch
    {
        "RemoveRegistryValues" or "WriteRegistryValues" => _rows.Has(MsiTables.Registry),
        "RemoveShortcuts" or "CreateShortcuts" => _rows.Has(MsiTables.Shortcut),
        "RemoveEnvironmentStrings" or "WriteEnvironmentStrings" => _rows.Has(MsiTables.Environment),
        "StopServices" or "DeleteServices" or "InstallServices" or "StartServices" =>
            _rows.Has(MsiTables.ServiceInstall) || _rows.Has(MsiTables.ServiceControl),
        "LaunchConditions" => _rows.Has(MsiTables.LaunchCondition),
        "RegisterFonts" or "UnregisterFonts" => _rows.Has(MsiTables.Font),
        "WriteIniValues" => _rows.Has(MsiTables.IniFile),
        "RemoveIniValues" => _rows.Has(MsiTables.RemoveIniFile),
        _ when action.EndsWith("Dlg", StringComparison.Ordinal) => false,
        _ => !TableDependentActions.Contains(action),
    };
}
