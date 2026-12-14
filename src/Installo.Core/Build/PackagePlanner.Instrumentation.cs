using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>ETW manifests and performance counters (<c>instrumentation:</c> in the YAML file).</summary>
/// <remarks>
/// Built on the same kind of custom action as <c>scripts:</c>: type 34 (exe with the install folder as working directory) plus 1024 deferred and
/// 2048 no impersonation, so the system tools run as LocalSystem. Every item gets a pair of actions per phase: a rollback action (plus 256) that
/// undoes the step, scheduled just before the action it undoes.
/// <list type="bullet">
/// <item>Install (<c>NOT Installed</c>): registers with <c>wevtutil.exe im</c> or <c>lodctr.exe /m</c>; its rollback unregisters. Sequence 6010-6099, after
/// RegisterUser (6000) and before RegisterProduct (6100), so the files are in place. The ranges of scripts (6410-6589) and native actions
/// (5710-5950, commit 6590) are not touched.</item>
/// <item>Uninstall (<c>REMOVE="ALL"</c>, and <c>NOT UPGRADINGPRODUCTCODE</c> unless <c>duringUpgrade</c>): unregisters with <c>wevtutil.exe um</c> or
/// <c>unlodctr.exe /m</c>; its rollback registers again. Sequence 1910-1999, after StopServices (1900) and the uninstall scripts (1810-1899),
/// before RemoveFiles (3500), so the manifest is still on disk. The unregister step ignores its exit code (type 64), so a provider that is already gone
/// never blocks an uninstall. Rollback steps also ignore their exit codes.</item>
/// </list>
/// Each item uses two sequence numbers (rollback, action), so 45 items per phase fit.
/// </remarks>
internal sealed partial class PackagePlanner
{
    private const int InstrumentationInstallFirstSequence = 6010;
    private const int InstrumentationInstallLastSequence = 6099;
    private const int InstrumentationUninstallFirstSequence = 1910;
    private const int InstrumentationUninstallLastSequence = 1999;

    // 34 exe in directory + 1024 deferred + 2048 no impersonation, + 256 rollback, + 64 continue.
    private const int InstrumentationTypeRun = ScriptTypeExeInDirectory | ScriptTypeDeferred | ScriptTypeNoImpersonate;
    private const int InstrumentationTypeRunIgnore = InstrumentationTypeRun | ScriptTypeContinue;
    private const int InstrumentationTypeRollback = InstrumentationTypeRun | 256 | ScriptTypeContinue;

    private void BuildInstrumentation()
    {
        var spec = _project.Instrumentation;
        if (spec.EtwManifests.Count == 0 && spec.PerfCounters.Count == 0)
        {
            return;
        }

        var installSlot = InstrumentationInstallFirstSequence;
        var uninstallSlot = InstrumentationUninstallFirstSequence;
        var etwNumber = 0;
        foreach (var etw in spec.EtwManifests)
        {
            etwNumber++;
            var what = $"The ETW manifest '{etw.Manifest}'";
            var manifest = FindFile(etw.Manifest);
            if (manifest is null)
            {
                Report(Severity.Error, InstrumentationCodes.ManifestNotInstalled, $"{what} is not among the installed files. 'manifest' is a path relative to the install folder and the file must be part of 'files'.");
                continue;
            }

            FileEntry? resource = null;
            if (etw.ResourceFile is not null && (resource = FindFile(etw.ResourceFile)) is null)
            {
                Report(Severity.Error, InstrumentationCodes.ResourceNotInstalled, $"The resource file '{etw.ResourceFile}' of {what.ToLowerInvariant()} is not among the installed files.");
                continue;
            }

            var feature = etw.Feature is null ? null : ResolveFeature(etw.Feature, what);
            if (etw.Feature is not null && feature is null)
            {
                continue;
            }

            var tool = $"\"{SystemFolder}wevtutil.exe\"";
            var path = InstalledPath(manifest);
            var resourceSwitches = resource is null ? "" : $" /rf:\"{InstalledPath(resource)}\" /mf:\"{InstalledPath(resource)}\"";
            if (!AddInstrumentation($"InstalloEtw{etwNumber}", what, feature, etw.DuringUpgrade,
                    install: $"{tool} im \"{path}\"{resourceSwitches}", uninstall: $"{tool} um \"{path}\"", ref installSlot, ref uninstallSlot))
            {
                return;
            }

            if (resource is null)
            {
                Report(Severity.Info, InstrumentationCodes.ManifestPaths,
                    $"{what} has no 'resourceFile', so wevtutil uses the resourceFileName and messageFileName written in the manifest: they must be the full paths of the installed files (for example %ProgramFiles%\\Acme\\Provider.dll). Set 'resourceFile' to register the installed file instead.");
            }
        }

        var perfNumber = 0;
        foreach (var perf in spec.PerfCounters)
        {
            perfNumber++;
            var what = $"The performance counter manifest '{perf.Manifest}'";
            var manifest = FindFile(perf.Manifest);
            if (manifest is null)
            {
                Report(Severity.Error, InstrumentationCodes.ManifestNotInstalled, $"{what} is not among the installed files. 'manifest' is a path relative to the install folder and the file must be part of 'files'.");
                continue;
            }

            var feature = perf.Feature is null ? null : ResolveFeature(perf.Feature, what);
            if (perf.Feature is not null && feature is null)
            {
                continue;
            }

            var path = InstalledPath(manifest);
            // The install folder ends with a backslash: written as "[INSTALLDIR]\" it reaches lodctr as one backslash and does not escape the closing quote.
            if (!AddInstrumentation($"InstalloPerf{perfNumber}", what, feature, perf.DuringUpgrade,
                    install: $"\"{SystemFolder}lodctr.exe\" /m:\"{path}\" \"[INSTALLDIR]\\\"", uninstall: $"\"{SystemFolder}unlodctr.exe\" /m:\"{path}\"", ref installSlot, ref uninstallSlot))
            {
                return;
            }
        }

        if (!HasErrors)
        {
            if (spec.PerfCounters.Count > 0)
            {
                Report(Severity.Info, InstrumentationCodes.PerfCountersMachineWide,
                    "Performance counters are registered for the whole machine with lodctr.exe: the counter DLL named in the manifest must stay in the install folder while the counters are registered, and the performance registry is rebuilt by Windows when needed.");
            }

            if (_project.Scope == InstallScope.PerUser)
            {
                Report(Severity.Warning, InstrumentationCodes.NeedsAdministrator,
                    "ETW manifests and performance counters are registered by LocalSystem commands that need administrator rights, but the package is per-user.");
            }
        }
    }

    /// <summary>System folder property: the 32-bit folder also exists on 32-bit Windows; System64Folder only on 64-bit Windows.</summary>
    private string SystemFolder => Is64Bit ? "[System64Folder]" : "[SystemFolder]";

    /// <summary>Adds the install pair (rollback, action) and the uninstall pair for one manifest. False when the reserved sequence ranges are full.</summary>
    private bool AddInstrumentation(string name, string what, string? feature, bool duringUpgrade, string install, string uninstall,
        ref int installSlot, ref int uninstallSlot)
    {
        var installCondition = feature is null ? "NOT Installed" : $"&{feature}=3 AND !{feature}<>3";
        var uninstallCondition = (feature is null ? "REMOVE~=\"ALL\"" : $"&{feature}=2 AND !{feature}=3") + (duringUpgrade ? "" : " AND NOT UPGRADINGPRODUCTCODE");

        foreach (var command in new[] { install, uninstall })
        {
            if (command.Length > 255)
            {
                Report(Severity.Error, InstrumentationCodes.TooLong,
                    $"The command line of {what} is {command.Length} characters; the CustomAction table allows 255. Use a shorter path.");
                return true;
            }
        }

        if (installSlot + 1 > InstrumentationInstallLastSequence || uninstallSlot + 1 > InstrumentationUninstallLastSequence)
        {
            Report(Severity.Error, InstrumentationCodes.TooMany,
                $"Too many instrumentation manifests: at most {(InstrumentationInstallLastSequence - InstrumentationInstallFirstSequence + 1) / 2} fit the reserved sequence numbers for install and for uninstall.");
            return false;
        }

        AddAction($"{name}InstallRollback", InstrumentationTypeRollback, uninstall, installCondition, installSlot++);
        AddAction($"{name}Install", InstrumentationTypeRun, install, installCondition, installSlot++);
        AddAction($"{name}UninstallRollback", InstrumentationTypeRollback, install, uninstallCondition, uninstallSlot++);
        AddAction($"{name}Uninstall", InstrumentationTypeRunIgnore, uninstall, uninstallCondition, uninstallSlot++);
        return true;
    }

    private void AddAction(string action, int type, string command, string condition, int sequence)
    {
        _rows.Add(MsiTables.CustomAction, action, type, "INSTALLDIR", command, null);
        _rows.Add(MsiTables.InstallExecuteSequence, action, condition, sequence);
    }
}
