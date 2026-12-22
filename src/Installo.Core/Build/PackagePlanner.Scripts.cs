using Installo.Core.Build.CustomActions;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>Scripts and executables that run during install, uninstall or repair (<c>scripts:</c> in the YAML file).</summary>
/// <remarks>
/// Each script and phase becomes one deferred custom action with the install folder as working directory. A script that runs as LocalSystem is a
/// type 1 action of the Installo native DLL with a row in <c>InstalloScript</c>: a standard user can start a repair and pass properties, so the
/// DLL uses the property values saved at first install there, passes each value as data and refuses a file that ordinary users can change (see
/// pinned.cpp and scripts.cpp). A script with <c>impersonate</c> has no more rights than the user and stays a plain type 34 action (8192 hidden
/// target when the arguments use a <c>[PROPERTY]</c>). <c>.ps1</c> files run through Windows PowerShell with <c>-NoProfile -NonInteractive -ExecutionPolicy Bypass -File</c>,
/// <c>.cmd</c> and <c>.bat</c> through <c>cmd.exe /c</c>, <c>.exe</c> files directly. Install and repair actions are scheduled after PublishProduct
/// (6410 and up, before the commit action at 6590), so files, registry values, services and tasks exist; uninstall actions run right after
/// InstallInitialize (1810 and up), before the files are removed. A major upgrade removes the old product through the same uninstall
/// sequence, so uninstall scripts are skipped when <c>UPGRADINGPRODUCTCODE</c> is set unless <c>duringUpgrade</c> is true.
/// A script that fails (and is not ignored) rolls the install back. Its own changes are undone only when it has a <c>rollback</c> file: that becomes a
/// rollback custom action (type 256, deferred) scheduled in the sequence slot right before the action it undoes. The <c>upgrade</c> phase runs
/// when an older version is being replaced (<c>NOT Installed AND INSTALLO_OLDER_FOUND</c>).
/// </remarks>
internal sealed partial class PackagePlanner
{
    private const int InstallScriptFirstSequence = 6410;
    private const int InstallScriptLastSequence = 6589;
    private const int UninstallScriptFirstSequence = 1810;
    private const int UninstallScriptLastSequence = 1899;

    private const int ScriptTypeExeInDirectory = 34;
    private const int ScriptTypeContinue = 64;
    private const int ScriptTypeRollback = 256;
    private const int ScriptTypeDeferred = 1024;
    private const int ScriptTypeNoImpersonate = 2048;
    private const int ScriptTypeHideTarget = 8192;

    // The scheduler checks the values and the folder of a first install, so it runs before the old version is removed (RemoveExistingProducts, 1410)
    // and before anything is copied. The settings are saved right before the first uninstall script (1810), and before RegisterProduct (6100).
    private const int ScriptScheduleSequence = 1409;
    private const int SettingsRollbackSequence = 1808;
    private const int SettingsExecuteSequence = 1809;

    internal const string ScriptScheduleAction = "InstalloScheduleScripts";
    internal const string ScriptScheduleExport = "Installo_ScriptSchedule";
    internal const string ScriptExecuteExport = "Installo_ScriptExecute";
    internal const string SettingsExecuteAction = "InstalloSettingsExec";
    internal const string SettingsExecuteExport = "Installo_SettingsExecute";
    internal const string SettingsRollbackAction = "InstalloSettingsRollback";
    internal const string SettingsRollbackExport = "Installo_SettingsRollback";

    private void BuildScripts()
    {
        if (_project.Scripts.Count == 0)
        {
            return;
        }

        var installSlot = InstallScriptFirstSequence;
        var uninstallSlot = UninstallScriptFirstSequence;
        var runsAsSystem = false;
        var number = 0;
        foreach (var spec in _project.Scripts)
        {
            number++;
            var what = $"The script '{spec.Run}'";
            var file = FindFile(spec.Run);
            if (file is null)
            {
                Report(Severity.Error, ScriptCodes.RunNotInstalled,
                    $"{what} is not among the installed files. 'run' is a path relative to the install folder (for example scripts\\setup.ps1) and the file must be part of 'files'.", spec);
                continue;
            }

            var feature = spec.Feature is null ? null : ResolveFeature(spec.Feature, what);
            if (spec.Feature is not null && feature is null)
            {
                continue;
            }

            var command = ScriptCommand(file, spec.Run, spec.Arguments);
            if (spec.Impersonate && command.Length > 255)
            {
                Report(Severity.Error, ScriptCodes.TooLong,
                    $"The command line of {what} is {command.Length} characters; the CustomAction table allows 255. Use shorter arguments or a shorter path.");
                continue;
            }

            string? rollbackCommand = null;
            string? rollbackPath = null;
            if (spec.Rollback is not null)
            {
                var rollbackFile = FindFile(spec.Rollback);
                if (rollbackFile is null)
                {
                    Report(Severity.Error, ScriptCodes.RunNotInstalled,
                        $"The rollback file '{spec.Rollback}' of {what} is not among the installed files. 'rollback' is a path relative to the install folder and the file must be part of 'files'.");
                    continue;
                }

                rollbackPath = InstalledPath(rollbackFile);
                rollbackCommand = ScriptCommand(rollbackFile, spec.Rollback, spec.RollbackArguments ?? spec.Arguments);
                if (spec.Impersonate && rollbackCommand.Length > 255)
                {
                    Report(Severity.Error, ScriptCodes.TooLong,
                        $"The rollback command line of {what} is {rollbackCommand.Length} characters; the CustomAction table allows 255. Use shorter arguments or a shorter path.");
                    continue;
                }
            }

            if (!spec.Impersonate && !CheckSystemScript(spec, what, file))
            {
                continue;
            }

            var type = ScriptTypeExeInDirectory | ScriptTypeDeferred
                | (spec.IgnoreExitCode ? ScriptTypeContinue : 0)
                | (spec.Arguments?.Contains('[') == true ? ScriptTypeHideTarget : 0);

            var rollbackType = ScriptTypeExeInDirectory | ScriptTypeDeferred | ScriptTypeRollback | ScriptTypeContinue
                | ((spec.RollbackArguments ?? spec.Arguments)?.Contains('[') == true ? ScriptTypeHideTarget : 0);

            foreach (var phase in spec.When)
            {
                var condition = ScriptCondition(spec, phase, feature);
                if (phase == ScriptPhase.Upgrade && FixedProductCode)
                {
                    Report(Severity.Warning, ScriptCodes.UpgradeNeedsMajorUpgrade,
                        $"{what} has 'when: upgrade', but 'product.productCode' is fixed (minor upgrade or patch mode), so there is no major upgrade and the script never runs. Use 'install' or 'repair'.");
                }

                if (condition.Length > 255)
                {
                    Report(Severity.Error, ScriptCodes.TooLong, $"The condition of {what} is {condition.Length} characters; the sequence table allows 255. Shorten 'condition'.");
                    continue;
                }

                var uninstall = phase == ScriptPhase.Uninstall;
                var slots = rollbackCommand is null ? 1 : 2; // the rollback action takes the slot right before the action it undoes
                var sequence = uninstall ? uninstallSlot : installSlot;
                if (sequence + slots - 1 > (uninstall ? UninstallScriptLastSequence : InstallScriptLastSequence))
                {
                    Report(Severity.Error, ScriptCodes.TooMany,
                        $"Too many scripts: at most {UninstallScriptLastSequence - UninstallScriptFirstSequence + 1} uninstall and {InstallScriptLastSequence - InstallScriptFirstSequence + 1} install or repair actions fit the reserved sequence numbers.");
                    return;
                }

                if (uninstall)
                {
                    uninstallSlot += slots;
                }
                else
                {
                    installSlot += slots;
                }

                var action = $"InstalloScript{number}{phase}";
                if (spec.Impersonate)
                {
                    _rows.Add(MsiTables.CustomAction, action, type, "INSTALLDIR", command, null);
                }
                else
                {
                    AddSystemScript(action, NativeCustomActions.TypeDeferred, phase, InstalledPath(file), spec.Arguments, spec.IgnoreExitCode);
                }

                if (rollbackCommand is not null)
                {
                    if (spec.Impersonate)
                    {
                        _rows.Add(MsiTables.CustomAction, action + "Rollback", rollbackType, "INSTALLDIR", rollbackCommand, null);
                    }
                    else
                    {
                        AddSystemScript(action + "Rollback", NativeCustomActions.TypeRollback, phase, rollbackPath!, spec.RollbackArguments ?? spec.Arguments, ignoreFailure: true);
                    }

                    _rows.Add(MsiTables.InstallExecuteSequence, action + "Rollback", condition, sequence);
                }

                _rows.Add(MsiTables.InstallExecuteSequence, action, condition, sequence + slots - 1);

                if (spec.IgnoreExitCode && !uninstall)
                {
                    Report(Severity.Info, ScriptCodes.IgnoredExitCode,
                        $"{what} ignores its exit code ({phase.ToString().ToLowerInvariant()}): a failure does not stop the install. Remove 'ignoreExitCode' if the script must succeed.");
                }
            }

            if (!spec.Impersonate)
            {
                runsAsSystem = true;
                if (_project.Scope == InstallScope.PerUser)
                {
                    Report(Severity.Warning, ScriptCodes.SystemInPerUser,
                        $"{what} runs as LocalSystem, which needs administrator rights, but the package is per-user. Set 'impersonate: true' to run it as the installing user.");
                }
            }
        }

        if (runsAsSystem)
        {
            EnsureNativeDll(BuildCodes.NativeDllMissing, "Scripts that run as LocalSystem");
            _rows.Add(MsiTables.CustomAction, NativeCustomActions.ActionRow(ScriptScheduleAction, NativeCustomActions.TypeImmediate, ScriptScheduleExport));
            _rows.Add(MsiTables.InstallExecuteSequence, ScriptScheduleAction, null, ScriptScheduleSequence);
            EnsureSettingsActions();
            Report(Severity.Info, ScriptCodes.RunsAsSystem,
                "Scripts run as LocalSystem by default: they have full rights on the machine and no access to the user's profile or mapped drives. Set 'impersonate: true' to run one as the installing user.");
        }
    }

    /// <summary>Checks the argument text of a script that runs as LocalSystem, and notes its files for the folder check. Reports and returns false on an error.</summary>
    private bool CheckSystemScript(ScriptSpec spec, string what, FileEntry file)
    {
        _nativeTargets.Add((what, file.Source.RelPath, true, true));
        if (spec.Rollback is not null && FindFile(spec.Rollback) is { } rollback)
        {
            _nativeTargets.Add(($"The rollback file '{spec.Rollback}' of {what}", rollback.Source.RelPath, true, true));
        }

        foreach (var text in new[] { spec.Arguments, spec.RollbackArguments })
        {
            if (text is null)
            {
                continue;
            }

            if (spec.Feature is not null || spec.When.Any(w => w is ScriptPhase.Repair or ScriptPhase.Uninstall))
            {
                WarnAboutRunProperties(text, $"The arguments of {what}", spec);
            }

            if (!CheckDeferredText(text, $"The arguments of {what}", spec))
            {
                return false;
            }

            WarnAboutBraces(text, $"The arguments of {what}", spec);
        }

        return true;
    }

    /// <summary>Checks a text whose <c>[PROPERTY]</c> references are expanded by a deferred native action. Reports and returns false on an error.</summary>
    private bool CheckDeferredText(string text, string what, object at)
    {
        if (NativeCustomActions.EnvironmentReference.Match(text) is { Success: true } environment)
        {
            Report(Severity.Error, BuildCodes.NativeReferenceNotExpanded,
                $"{what} have the environment reference {environment.Value}, which is not allowed there: a standard user who starts a repair controls the environment. Use a property instead.", at);
            return false;
        }

        if (text.Any(c => c is '\uE000' or '\uE001' || (c < ' ' && c is not ('\t' or '\r' or '\n'))))
        {
            Report(Severity.Error, BuildCodes.NativeReferenceNotExpanded, $"{what} have a control or private-use character, which cannot be passed to the installer actions.", at);
            return false;
        }

        return true;
    }

    private void WarnAboutBraces(string text, string what, object at)
    {
        if (ConditionalGroup().IsMatch(text))
        {
            Report(Severity.Warning, ScriptCodes.BracesAreLiteral,
                $"{what} have a property reference inside braces. The braces are passed as written; they do not make the text optional.", at);
        }
    }

    // Set by Windows Installer or the user for one run. The ones with a fixed shape (kRunStates in pinned.cpp: UPGRADINGPRODUCTCODE, REMOVE, REINSTALL,
    // Installed, UILevel ...) reach the action live; these do not.
    private static readonly string[] FrozenRunProperties =
    [
        "ACTION", "AFTERREBOOT", "ComputerName", "Date", "LogonUser", "OriginalDatabase", "PATCH", "RESUME", "ROOTDRIVE", "SOURCEDIR", "SourceDir", "TRANSFORMS",
        "Time", "UserLanguageID", "UserSID", "MSIPATCHREMOVE", "MsiPatchRemovalList", "MsiSystemRebootPending", "ReplacedInUseFiles", "UpdateStarted",
    ];

    private void WarnAboutRunProperties(string text, string what, object at)
    {
        if (AnyPropertyReference().Matches(text).Select(m => m.Groups[1].Value).FirstOrDefault(FrozenRunProperties.Contains) is { } name)
        {
            Report(Severity.Warning, ScriptCodes.RunPropertyIsFrozen,
                $"{what} use [{name}], which describes one run of the installer. A repair or uninstall gets the value of the first install, not its own.", at);
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\{[^{}]*\[[A-Za-z_][A-Za-z0-9_.]*\][^{}]*\}")]
    private static partial System.Text.RegularExpressions.Regex ConditionalGroup();

    private void AddSystemScript(string action, int type, ScriptPhase phase, string path, string? arguments, bool ignoreFailure)
    {
        _rows.Add(MsiTables.CustomAction, NativeCustomActions.ActionRow(action, type | (ignoreFailure ? ScriptTypeContinue : 0), ScriptExecuteExport));
        _rows.Add(NativeTables.Script, action, phase.ToString(), path, string.IsNullOrWhiteSpace(arguments) ? null : arguments.Trim(), ignoreFailure ? "Yes" : "No");
        _hiddenProperties.Add(action);
    }

    /// <summary>
    /// Adds the actions that save the property values used by scripts and .NET actions at first install (their schedulers set the data), and the
    /// commit action that deletes them on uninstall, when no other feature added it.
    /// </summary>
    private void EnsureSettingsActions()
    {
        bool Planned(string action) => _rows.Rows(MsiTables.CustomAction).Any(r => (string)r[0]! == action);
        if (!Planned(SettingsExecuteAction))
        {
            _rows.Add(MsiTables.CustomAction, NativeCustomActions.ActionRow(SettingsRollbackAction, NativeCustomActions.TypeRollback, SettingsRollbackExport));
            _rows.Add(MsiTables.CustomAction, NativeCustomActions.ActionRow(SettingsExecuteAction, NativeCustomActions.TypeDeferred, SettingsExecuteExport));
            _rows.Add(MsiTables.InstallExecuteSequence, SettingsRollbackAction, $"{SettingsRollbackAction}<>\"\"", SettingsRollbackSequence);
            _rows.Add(MsiTables.InstallExecuteSequence, SettingsExecuteAction, $"{SettingsExecuteAction}<>\"\"", SettingsExecuteSequence);
            _hiddenProperties.Add(SettingsRollbackAction);
            _hiddenProperties.Add(SettingsExecuteAction);
        }

        if (!Planned(NativeCustomActions.CommitAction))
        {
            _rows.Add(MsiTables.CustomAction, NativeCustomActions.CommitActionRow);
            _rows.Add(MsiTables.InstallExecuteSequence, NativeCustomActions.CommitSequenceRow);
            _hiddenProperties.Add(NativeCustomActions.CommitAction);
        }
    }

    /// <summary>Full command line of an impersonated script: the host program (quoted), its fixed switches, the installed file and the user's arguments.</summary>
    private string ScriptCommand(FileEntry file, string run, string? scriptArguments)
    {
        // The 32-bit system folder also exists on 32-bit Windows; System64Folder only on 64-bit Windows.
        var system = Is64Bit ? "[System64Folder]" : "[SystemFolder]";
        var path = InstalledPath(file);
        var arguments = string.IsNullOrWhiteSpace(scriptArguments) ? "" : " " + scriptArguments.Trim();
        return Path.GetExtension(run).ToLowerInvariant() switch
        {
            ".ps1" => $"\"{system}WindowsPowerShell\\v1.0\\powershell.exe\" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{path}\"{arguments}",
            ".cmd" or ".bat" => $"\"{system}cmd.exe\" /c \"\"{path}\"{arguments}\"",
            _ => $"\"{path}\"{arguments}",
        };
    }

    /// <summary>Sequence condition: the phase (and feature state) AND the optional extra condition.</summary>
    private string ScriptCondition(ScriptSpec spec, ScriptPhase phase, string? feature)
    {
        var baseCondition = phase switch
        {
            ScriptPhase.Install => feature is null ? "NOT Installed" : $"&{feature}=3 AND !{feature}<>3",
            ScriptPhase.Repair => feature is null ? "Installed AND REINSTALL" : $"Installed AND REINSTALL AND &{feature}=3",
            ScriptPhase.Upgrade => $"NOT Installed AND {OlderFoundProperty}" + (feature is null ? "" : $" AND &{feature}=3"),
            _ => (feature is null ? "REMOVE~=\"ALL\"" : $"&{feature}=2 AND !{feature}=3") + (spec.DuringUpgrade ? "" : " AND NOT UPGRADINGPRODUCTCODE"),
        };

        return string.IsNullOrWhiteSpace(spec.Condition) ? baseCondition : $"{baseCondition} AND ({spec.Condition.Trim()})";
    }
}
