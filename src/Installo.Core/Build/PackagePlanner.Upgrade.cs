using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;

namespace Installo.Core.Build;

/// <summary>Fixed ProductCode (minor upgrade / patch mode) and stable File.Sequence numbers against a baseline.</summary>
/// <remarks>
/// With a baseline MSI every file that already existed keeps its sequence number and new files are numbered after the
/// highest baseline sequence. Removed files leave gaps, which Windows Installer allows. The cabinet stays a single one
/// and is written in sequence order, and Media.LastSequence is the highest sequence in use. Without a baseline the
/// numbers are 1..n in the deterministic file order.
/// </remarks>
internal sealed partial class PackagePlanner
{
    private readonly Dictionary<string, int> _sequenceByKey = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, int>? _baselineSequences;
    private int _nextSequence;
    private int _keptSequences;

    /// <summary>The released MSI whose File.Sequence numbers are kept; null for none.</summary>
    public string? BaselineMsi { get; init; }

    /// <summary>True when <c>product.productCode</c> is a fixed GUID (minor upgrade / patch mode), or for a merge module, which has no upgrade rules of its own.</summary>
    private bool FixedProductCode => _project.Module is not null || _project.Product.ProductCode is { } code && code != Guid.Empty;

    /// <summary>The fixed ProductCode when there is one, otherwise the derived one.</summary>
    private string ChooseProductCode(string derived) =>
        _project.Product.ProductCode is { } code && code != Guid.Empty ? DeterministicGuid.ToMsiString(code) : derived;

    private void LoadBaselineSequences()
    {
        if (string.IsNullOrWhiteSpace(BaselineMsi))
        {
            return;
        }

        _baselineSequences = BaselineSequences.TryLoad(BaselineMsi, out var error);
        if (_baselineSequences is null)
        {
            Report(Severity.Warning, MinorUpgradeCodes.BaselineUnreadable,
                $"The baseline MSI could not be read, so the File.Sequence numbers are not kept: {error}");
            return;
        }

        _nextSequence = _baselineSequences.Count == 0 ? 0 : _baselineSequences.Values.Max();
    }

    /// <summary>The sequence of a file key: the baseline one when it existed, otherwise the next free number.</summary>
    private int AllocateSequence(string key)
    {
        int sequence;
        if (_baselineSequences is not null && _baselineSequences.TryGetValue(key, out var kept))
        {
            sequence = kept;
            _keptSequences++;
        }
        else
        {
            sequence = ++_nextSequence;
        }

        _sequenceByKey[key] = sequence;
        return sequence;
    }

    /// <summary>The cabinet content in File.Sequence order (the order Windows Installer requires).</summary>
    private List<CabEntry> OrderedCabinetFiles() =>
        _cabinetFiles.OrderBy(e => _sequenceByKey[e.Key]).ToList();

    private int LastSequence => _sequenceByKey.Count == 0 ? 0 : _sequenceByKey.Values.Max();

    private void ReportSequenceSummary()
    {
        if (_baselineSequences is null)
        {
            return;
        }

        Report(Severity.Info, MinorUpgradeCodes.SequencesKept,
            $"File sequence numbers were kept from the baseline for {_keptSequences} file(s); {_sequenceByKey.Count - _keptSequences} new file(s) were numbered after the highest baseline sequence.");
    }

    /// <summary>Sequence of RemoveExistingProducts by default: between InstallValidate and InstallInitialize, the old product is removed first.</summary>
    private const int RemoveExistingEarlySequence = 1410;

    /// <summary>Sequence of RemoveExistingProducts with <c>upgrade.replace: changed</c>: right after InstallFinalize (6600).</summary>
    private const int RemoveExistingLateSequence = 6601;

    /// <summary>Property that marks a package built with <c>upgrade.replace: changed</c> (the Upgrade Guard accepts the late RemoveExistingProducts then).</summary>
    internal const string ReplaceChangedProperty = "INSTALLO_REPLACE_CHANGED";

    /// <summary>The REINSTALLMODE written in <c>replace: changed</c> mode: replace files that are missing, of an equal or older version, or unversioned and different.</summary>
    internal const string ReplaceChangedReinstallMode = "emus";

    /// <summary>
    /// <c>upgrade.replace: changed</c> on a package that builds a major upgrade: the new version is installed over the old one and the old product is
    /// removed afterwards (RemoveExistingProducts after InstallFinalize). Windows Installer then applies its file versioning rules to every file that is
    /// already on disk, so only files that differ are replaced, and a component with the same GUID in both versions is kept (the old product only
    /// removes components the new version no longer has). Component GUIDs come from UpgradeCode, platform and logical path, not from the version,
    /// so they are the same in every version.
    /// </summary>
    private bool ReplaceChanged => !FixedProductCode && _project.Upgrade.Replace == UpgradeReplace.Changed;

    /// <summary>
    /// Rejects what cannot work when the old product is removed after the new one is installed. The uninstall actions of the old product run then,
    /// after the new files, services and registrations exist: an action that undoes a registration during an upgrade (<c>duringUpgrade</c>) would
    /// undo the new one.
    /// </summary>
    private void CheckReplaceChanged()
    {
        if (_project.Upgrade.Replace != UpgradeReplace.Changed)
        {
            return;
        }

        if (FixedProductCode)
        {
            Report(Severity.Warning, UpgradeBuildCodes.ReplaceFixedProductCode,
                "'upgrade.replace: changed' has no effect because 'product.productCode' is a fixed GUID: no major upgrade is built (the product never replaces another one), so it is ignored. Remove 'replace', or use 'productCode: auto'.");
            return;
        }

        if (_project.Upgrade.AllowDowngrade)
        {
            Report(Severity.Error, UpgradeBuildCodes.ReplaceAllowDowngrade,
                "'upgrade.replace: changed' cannot be combined with 'upgrade.allowDowngrade'. Windows Installer keeps a file that has a higher version than the one in the package, so installing an older version over a newer one would leave the newer files in place. Use 'replace: all' (the default) when downgrades are allowed.");
        }

        foreach (var script in _project.Scripts.Where(s => s.DuringUpgrade && s.When.Contains(ScriptPhase.Uninstall)))
        {
            Report(Severity.Error, UpgradeBuildCodes.ReplaceScriptDuringUpgrade,
                $"The script '{script.Run}' runs on uninstall with 'duringUpgrade: true', but with 'upgrade.replace: changed' the old product is removed after the new version is installed, so the script would run after the new files exist and could undo what the new version just set up. Remove 'duringUpgrade' (or move the work to a script with 'when: upgrade'), or use 'replace: all'.", script);
        }

        foreach (var manifest in _project.Instrumentation.EtwManifests.Where(m => m.DuringUpgrade))
        {
            Report(Severity.Error, UpgradeBuildCodes.ReplaceInstrumentationDuringUpgrade,
                $"The ETW manifest '{manifest.Manifest}' is unregistered during an upgrade ('duringUpgrade: true'), but with 'upgrade.replace: changed' the old product is removed after the new version registered it, so the new registration would be removed. Remove 'duringUpgrade', or use 'replace: all'.", manifest);
        }

        foreach (var manifest in _project.Instrumentation.PerfCounters.Where(m => m.DuringUpgrade))
        {
            Report(Severity.Error, UpgradeBuildCodes.ReplaceInstrumentationDuringUpgrade,
                $"The performance counter manifest '{manifest.Manifest}' is unregistered during an upgrade ('duringUpgrade: true'), but with 'upgrade.replace: changed' the old product is removed after the new version registered it, so the new registration would be removed. Remove 'duringUpgrade', or use 'replace: all'.", manifest);
        }
    }

    private void CheckFixedProductCode()
    {
        if (!FixedProductCode || _project.Module is not null)
        {
            return;
        }

        if (_project.Upgrade.AllowSameVersionUpgrade)
        {
            Report(Severity.Warning, MinorUpgradeCodes.FixedProductCodeConflict,
                "'product.productCode' is a fixed GUID, but 'upgrade.allowSameVersionUpgrade' makes every build a new product (major upgrade). Remove one of them: a fixed ProductCode means minor upgrade or patch, 'auto' means major upgrade.");
        }

        if (_project.Upgrade.AllowDowngrade)
        {
            Report(Severity.Warning, MinorUpgradeCodes.FixedProductCodeConflict,
                "'product.productCode' is a fixed GUID, but 'upgrade.allowDowngrade' only applies to major upgrades, which a fixed ProductCode does not build. It is ignored.");
        }

        if (_baselineSequences is null)
        {
            Report(Severity.Info, MinorUpgradeCodes.FixedProductCodeNoBaseline,
                "'product.productCode' is a fixed GUID (minor upgrade / patch mode) but no baseline MSI was given. Build later versions with --baseline <previous.msi> (or 'upgrade.baseline') so existing files keep their File.Sequence numbers, which patches need.");
        }
    }
}
