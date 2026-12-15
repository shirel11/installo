using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>Device drivers installed with <c>pnputil</c> (<c>drivers:</c> in the YAML file). Per-machine packages only.</summary>
/// <remarks>
/// A driver is added by a deferred JScript custom action (type 5 + 1024 deferred + 2048 no impersonation) whose source is the Binary
/// stream <c>InstalloDriverScript</c>. It runs <c>pnputil /add-driver "&lt;inf&gt;" /install</c> and remembers the published name Windows gave the
/// package (<c>oem12.inf</c>) in <c>HKLM\SOFTWARE\Installo\Drivers\{UpgradeCode}</c> (one value per inf file), because only that name can be
/// deleted again. Script custom actions get their data through the property that is named like the action (CustomActionData), which a type 51
/// action sets right before. Per driver the install uses four sequence slots: rollback data, rollback (removes the driver), data, add.
/// The install runs after InstallServices and before StartServices (5801-5849); it runs on a fresh install and on repair, its rollback only on
/// a fresh install, so a failed repair does not remove a driver that was there before. Uninstall (2001-2099, after DeleteServices) runs
/// <c>pnputil /delete-driver oemNN.inf /uninstall</c> and deletes the registry value. A major upgrade keeps the driver: the old product skips
/// the removal (<c>UPGRADINGPRODUCTCODE</c>) and the new product adds its package again, deleting the previous published package when the name changed.
/// </remarks>
internal sealed partial class PackagePlanner
{
    private const string DriverScriptBinary = "InstalloDriverScript";
    private const int DriverInstallFirstSequence = 5801;
    private const int DriverInstallLastSequence = 5849;
    private const int DriverUninstallFirstSequence = 2001;
    private const int DriverUninstallLastSequence = 2099;
    private const int DriverTypeJScript = 5;

    /// <summary>The JScript that runs inside the Windows Installer script engine. Data comes as <c>inf|registry key|value name</c>.</summary>
    internal const string DriverScript = """
        // Installo driver helper (deferred custom action). CustomActionData: <inf file>|<registry key>|<value name>
        function data() {
            var p = Session.Property("CustomActionData").split("|");
            return { inf: p[0], key: "HKLM\\" + p[1] + "\\", name: p[2] };
        }
        function log(text) {
            try {
                var r = Session.Installer.CreateRecord(1);
                r.StringData(0) = "Installo drivers: " + text;
                Session.Message(0x04000000, r);
            } catch (e) { }
        }
        function pnputil(args) {
            var fso = new ActiveXObject("Scripting.FileSystemObject");
            var sh = new ActiveXObject("WScript.Shell");
            var exe = fso.GetSpecialFolder(0).Path + "\\Sysnative\\pnputil.exe";
            if (!fso.FileExists(exe)) { exe = fso.GetSpecialFolder(1).Path + "\\pnputil.exe"; }
            var tmp = fso.GetSpecialFolder(2).Path + "\\" + fso.GetTempName();
            var code = sh.Run('%ComSpec% /c ""' + exe + '" ' + args + ' > "' + tmp + '" 2>&1"', 0, true);
            var out = "";
            if (fso.FileExists(tmp)) {
                var f = fso.OpenTextFile(tmp, 1);
                if (!f.AtEndOfStream) { out = f.ReadAll(); }
                f.Close();
                fso.DeleteFile(tmp, true);
            }
            return { code: code, out: out };
        }
        function published(d) {
            try {
                var v = new ActiveXObject("WScript.Shell").RegRead(d.key + d.name);
                return /^oem\d+\.inf$/i.test(v) ? v : "";
            } catch (e) { return ""; }
        }
        function InstallDriver() {
            var d = data();
            var r = pnputil('/add-driver "' + d.inf + '" /install');
            log("pnputil /add-driver exit code " + r.code);
            if (r.code != 0 && r.code != 3010) { log(r.out); return 3; }
            var m = /oem\d+\.inf/i.exec(r.out);
            if (!m) { log("the published name was not found in the pnputil output"); return 1; }
            var old = published(d);
            if (old != "" && old.toLowerCase() != m[0].toLowerCase()) { pnputil("/delete-driver " + old + " /uninstall"); }
            new ActiveXObject("WScript.Shell").RegWrite(d.key + d.name, m[0], "REG_SZ");
            return 1;
        }
        function RemoveDriver() {
            var d = data();
            var oem = published(d);
            if (oem == "") { log("no published name is remembered for " + d.inf + "; the driver package was not removed"); return 1; }
            var r = pnputil("/delete-driver " + oem + " /uninstall");
            log("pnputil /delete-driver " + oem + " exit code " + r.code);
            try { new ActiveXObject("WScript.Shell").RegDelete(d.key + d.name); } catch (e) { }
            return 1;
        }
        """;

    private void BuildDrivers()
    {
        if (_project.Drivers.Count == 0)
        {
            return;
        }

        var installSlot = DriverInstallFirstSequence;
        var uninstallSlot = DriverUninstallFirstSequence;
        var scriptReady = false;
        var number = 0;
        var added = false;
        foreach (var spec in _project.Drivers)
        {
            number++;
            var what = $"The driver '{spec.Inf}'";
            var file = FindFile(spec.Inf);
            if (file is null)
            {
                Report(Severity.Error, DriverCodes.InfNotInstalled,
                    $"{what} is not among the installed files. 'inf' is a path relative to the install folder (for example drivers\\device.inf), and the .inf, its .sys and .cat files must be part of 'files'.");
                continue;
            }

            var feature = spec.Feature is null ? null : ResolveFeature(spec.Feature, what);
            if (spec.Feature is not null && feature is null)
            {
                continue;
            }

            if (installSlot + 3 > DriverInstallLastSequence || uninstallSlot + 1 > DriverUninstallLastSequence)
            {
                Report(Severity.Error, DriverCodes.TooMany,
                    $"Too many drivers: at most {(DriverInstallLastSequence - DriverInstallFirstSequence + 1) / 4} fit the reserved sequence numbers.");
                return;
            }

            if (!scriptReady && !AddDriverScript())
            {
                return;
            }

            scriptReady = true;
            var valueName = spec.Inf.Replace('\\', '/');
            var data = $"{InstalledPath(file)}|{Names.EscapeFormatted(DriverRegistryKey)}|{Names.EscapeFormatted(valueName)}";
            if (data.Length > 255)
            {
                Report(Severity.Error, DriverCodes.InfPathTooLong, $"The path of {what} is too long: the data passed to the driver action is {data.Length} characters (the limit is 255). Use a shorter path.");
                continue;
            }

            var addCondition = feature is null ? "NOT Installed OR REINSTALL" : $"&{feature}=3 AND (!{feature}<>3 OR REINSTALL)";
            var undoCondition = feature is null ? "NOT Installed" : $"&{feature}=3 AND !{feature}<>3";
            var removeCondition = (feature is null ? "REMOVE~=\"ALL\"" : $"&{feature}=2 AND !{feature}=3") + " AND NOT UPGRADINGPRODUCTCODE";

            var add = $"InstalloDriver{number}Add";
            var undo = $"InstalloDriver{number}AddUndo";
            SetDriverData(undo + "Data", undo, data, undoCondition, installSlot);
            AddDriverAction(undo, "RemoveDriver", rollback: true, undoCondition, installSlot + 1);
            SetDriverData(add + "Data", add, data, addCondition, installSlot + 2);
            AddDriverAction(add, "InstallDriver", rollback: false, addCondition, installSlot + 3);
            installSlot += 4;
            added = true;

            var remove = $"InstalloDriver{number}Remove";
            SetDriverData(remove + "Data", remove, data, removeCondition, uninstallSlot);
            AddDriverAction(remove, "RemoveDriver", rollback: false, removeCondition, uninstallSlot + 1);
            uninstallSlot += 2;
        }

        if (added)
        {
            Report(Severity.Info, DriverCodes.Notes,
                "Drivers are added with pnputil as LocalSystem, so the .inf, its .sys and .cat files must be installed with the package and the driver must be signed for the target Windows. A driver still used by a device when the product is removed stays on the computer.");
        }
    }

    /// <summary>The registry key (below HKLM) where the published driver names are remembered, one value per inf file.</summary>
    private string DriverRegistryKey => $@"SOFTWARE\Installo\Drivers\{Ids.DeterministicGuid.ToMsiString(_project.Product.UpgradeCode)}";

    /// <summary>Sets CustomActionData (type 51, property named like the deferred action).</summary>
    private void SetDriverData(string action, string property, string data, string condition, int sequence)
    {
        _rows.Add(MsiTables.CustomAction, action, 51, property, data, null);
        _rows.Add(MsiTables.InstallExecuteSequence, action, condition, sequence);
    }

    /// <summary>The deferred JScript action (rollback or not).</summary>
    private void AddDriverAction(string action, string function, bool rollback, string condition, int sequence)
    {
        var type = DriverTypeJScript | ScriptTypeDeferred | ScriptTypeNoImpersonate | (rollback ? ScriptTypeRollback | ScriptTypeContinue : 0);
        _rows.Add(MsiTables.CustomAction, action, type, DriverScriptBinary, function, null);
        _rows.Add(MsiTables.InstallExecuteSequence, action, condition, sequence);
    }

    private bool AddDriverScript()
    {
        try
        {
            Directory.CreateDirectory(_scratchDirectory);
            var path = Path.Combine(_scratchDirectory, "installo-driver-" + Guid.NewGuid().ToString("N") + ".js");
            File.WriteAllText(path, DriverScript.ReplaceLineEndings("\r\n"), new System.Text.UTF8Encoding(false));
            TemporaryFiles.Add(path);
            _rows.Add(MsiTables.Binary, DriverScriptBinary, new FileInfo(path));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Report(Severity.Error, BuildCodes.FileUnreadable, $"The driver script could not be written: {ex.Message}");
            return false;
        }
    }
}
