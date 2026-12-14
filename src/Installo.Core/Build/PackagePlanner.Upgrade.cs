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

    /// <summary>True when <c>product.productCode</c> is a fixed GUID (minor upgrade / patch mode).</summary>
    private bool FixedProductCode => _project.Product.ProductCode is { } code && code != Guid.Empty;

    /// <summary>The fixed ProductCode when there is one, otherwise the derived one.</summary>
    private string ChooseProductCode(string derived) =>
        FixedProductCode ? DeterministicGuid.ToMsiString(_project.Product.ProductCode!.Value) : derived;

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

    private void CheckFixedProductCode()
    {
        if (!FixedProductCode)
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
