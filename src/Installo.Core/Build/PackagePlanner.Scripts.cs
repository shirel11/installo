using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>Scripts and executables that run during install, uninstall or repair (<c>scripts:</c> in the YAML file).</summary>
/// <remarks>
/// Each script and phase becomes one deferred custom action (type 34: exe with the install folder as working directory, plus 1024 deferred,
/// 2048 no impersonation unless <c>impersonate</c>, 64 continue when <c>ignoreExitCode</c>, 8192 hidden target when the arguments use a
/// <c>[PROPERTY]</c>). <c>.ps1</c> files run through Windows PowerShell with <c>-NoProfile -NonInteractive -ExecutionPolicy Bypass -File</c>,
/// <c>.cmd</c> and <c>.bat</c> through <c>cmd.exe /c</c>, <c>.exe</c> files directly. Install and repair actions are scheduled after PublishProduct
/// (6410 and up, before the commit action at 6590), so files, registry values, services and tasks exist; uninstall actions run right after
/// InstallInitialize (1810 and up), before the files are removed. A major upgrade removes the old product through the same uninstall
/// sequence, so uninstall scripts are skipped when <c>UPGRADINGPRODUCTCODE</c> is set unless <c>duringUpgrade</c> is true.
/// There is no rollback action: a script that fails (and is not ignored) rolls the install back, but its own changes are not undone.
/// </remarks>
internal sealed partial class PackagePlanner
{
    private const int InstallScriptFirstSequence = 6410;
    private const int InstallScriptLastSequence = 6589;
    private const int UninstallScriptFirstSequence = 1810;
    private const int UninstallScriptLastSequence = 1899;

    private const int ScriptTypeExeInDirectory = 34;
    private const int ScriptTypeContinue = 64;
    private const int ScriptTypeDeferred = 1024;
    private const int ScriptTypeNoImpersonate = 2048;
    private const int ScriptTypeHideTarget = 8192;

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
                    $"{what} is not among the installed files. 'run' is a path relative to the install folder (for example scripts\\setup.ps1) and the file must be part of 'files'.");
                continue;
            }

            var feature = spec.Feature is null ? null : ResolveFeature(spec.Feature, what);
            if (spec.Feature is not null && feature is null)
            {
                continue;
            }

            var command = ScriptCommand(file, spec);
            if (command.Length > 255)
            {
                Report(Severity.Error, ScriptCodes.TooLong,
                    $"The command line of {what} is {command.Length} characters; the CustomAction table allows 255. Use shorter arguments or a shorter path.");
                continue;
            }

            var type = ScriptTypeExeInDirectory | ScriptTypeDeferred
                | (spec.Impersonate ? 0 : ScriptTypeNoImpersonate)
                | (spec.IgnoreExitCode ? ScriptTypeContinue : 0)
                | (spec.Arguments?.Contains('[') == true ? ScriptTypeHideTarget : 0);

            foreach (var phase in spec.When)
            {
                var condition = ScriptCondition(spec, phase, feature);
                if (condition.Length > 255)
                {
                    Report(Severity.Error, ScriptCodes.TooLong, $"The condition of {what} is {condition.Length} characters; the sequence table allows 255. Shorten 'condition'.");
                    continue;
                }

                var uninstall = phase == ScriptPhase.Uninstall;
                var sequence = uninstall ? uninstallSlot : installSlot;
                if (sequence > (uninstall ? UninstallScriptLastSequence : InstallScriptLastSequence))
                {
                    Report(Severity.Error, ScriptCodes.TooMany,
                        $"Too many scripts: at most {UninstallScriptLastSequence - UninstallScriptFirstSequence + 1} uninstall and {InstallScriptLastSequence - InstallScriptFirstSequence + 1} install or repair actions fit the reserved sequence numbers.");
                    return;
                }

                if (uninstall)
                {
                    uninstallSlot++;
                }
                else
                {
                    installSlot++;
                }

                var action = $"InstalloScript{number}{phase}";
                _rows.Add(MsiTables.CustomAction, action, type, "INSTALLDIR", command, null);
                _rows.Add(MsiTables.InstallExecuteSequence, action, condition, sequence);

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
            Report(Severity.Info, ScriptCodes.RunsAsSystem,
                "Scripts run as LocalSystem by default: they have full rights on the machine and no access to the user's profile or mapped drives. Set 'impersonate: true' to run one as the installing user.");
        }
    }

    /// <summary>Full command line of a script: the host program (quoted), its fixed switches, the installed file and the user's arguments.</summary>
    private string ScriptCommand(FileEntry file, ScriptSpec spec)
    {
        // The 32-bit system folder also exists on 32-bit Windows; System64Folder only on 64-bit Windows.
        var system = Is64Bit ? "[System64Folder]" : "[SystemFolder]";
        var path = InstalledPath(file);
        var arguments = string.IsNullOrWhiteSpace(spec.Arguments) ? "" : " " + spec.Arguments.Trim();
        return Path.GetExtension(spec.Run).ToLowerInvariant() switch
        {
            ".ps1" => $"\"{system}WindowsPowerShell\\v1.0\\powershell.exe\" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{path}\"{arguments}",
            ".cmd" or ".bat" => $"\"{system}cmd.exe\" /c \"\"{path}\"{arguments}\"",
            _ => $"\"{path}\"{arguments}",
        };
    }

    /// <summary>Sequence condition: the phase (and feature state) AND the optional extra condition.</summary>
    private static string ScriptCondition(ScriptSpec spec, ScriptPhase phase, string? feature)
    {
        var baseCondition = phase switch
        {
            ScriptPhase.Install => feature is null ? "NOT Installed" : $"&{feature}=3 AND !{feature}<>3",
            ScriptPhase.Repair => feature is null ? "Installed AND REINSTALL" : $"Installed AND REINSTALL AND &{feature}=3",
            _ => (feature is null ? "REMOVE~=\"ALL\"" : $"&{feature}=2 AND !{feature}=3") + (spec.DuringUpgrade ? "" : " AND NOT UPGRADINGPRODUCTCODE"),
        };

        return string.IsNullOrWhiteSpace(spec.Condition) ? baseCondition : $"{baseCondition} AND ({spec.Condition.Trim()})";
    }
}
