using System.Globalization;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Lint;
using Installo.Core.Msi;

namespace Installo.Core.Patching;

/// <summary>
/// Upgrade Guard style checks for patching. A patch is applied to an installed product as a set of file and
/// table changes, so the identity of the product and of its components has to stay exactly the same.
/// </summary>
public static class PatchGuard
{
    /// <summary>Compares the target (new build) with the baseline (the installed version the patch updates).</summary>
    /// <param name="baselineMsi">The released MSI.</param>
    /// <param name="targetMsi">The MSI that contains the update.</param>
    /// <param name="allowProductCodeChange">True when the target ProductCode will be set to the baseline one before patching.</param>
    public static IReadOnlyList<Diagnostic> Check(string baselineMsi, string targetMsi, bool allowProductCodeChange = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baselineMsi);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetMsi);

        MsiSnapshot baseline, target;
        Dictionary<string, int> baselineSequence, targetSequence;
        try
        {
            baseline = MsiSnapshot.Load(baselineMsi);
            target = MsiSnapshot.Load(targetMsi);
            baselineSequence = FileSequences(baselineMsi);
            targetSequence = FileSequences(targetMsi);
        }
        catch (MsiException ex)
        {
            return [new Diagnostic(PatchCodes.Unreadable, Severity.Error, $"An MSI could not be read for the patch check: {ex.Message}")];
        }

        var found = new List<Diagnostic>();
        CheckIdentity(baseline, target, allowProductCodeChange, found);
        CheckComponents(baseline, target, found);
        CheckSequences(baseline, target, baselineSequence, targetSequence, found);
        return found;
    }

    private static void Error(List<Diagnostic> list, string code, string message) =>
        list.Add(new Diagnostic(code, Severity.Error, message));

    private static void CheckIdentity(MsiSnapshot baseline, MsiSnapshot target, bool allowProductCodeChange, List<Diagnostic> found)
    {
        if (!baseline.Prop("ProductCode").Equals(target.Prop("ProductCode"), StringComparison.OrdinalIgnoreCase) && !allowProductCodeChange)
        {
            Error(found, PatchCodes.ProductCodeDiffers,
                $"The ProductCode differs ({baseline.Prop("ProductCode")} in the baseline, {target.Prop("ProductCode")} in the target). A patch updates the installed product in place, so both packages need the same ProductCode. "
                + "By default Installo derives a new ProductCode per version (major upgrade). Set 'product.productCode' to one fixed GUID in the YAML and rebuild both versions, or pass --align-product-code to patch against the baseline's ProductCode.");
        }

        if (!baseline.Prop("UpgradeCode").Equals(target.Prop("UpgradeCode"), StringComparison.OrdinalIgnoreCase))
        {
            Error(found, PatchCodes.UpgradeCodeDiffers,
                $"The UpgradeCode differs ({baseline.Prop("UpgradeCode")} and {target.Prop("UpgradeCode")}). The packages are different products; a patch cannot update one into the other.");
        }

        if (!baseline.Platform.Equals(target.Platform, StringComparison.Ordinal))
        {
            Error(found, PatchCodes.PlatformDiffers, $"The platform differs ({baseline.Platform} and {target.Platform}). A patch cannot change the platform of a product.");
        }

        string previousText = baseline.Prop("ProductVersion"), currentText = target.Prop("ProductVersion");
        bool previousOk = MsiVersion.TryParse(previousText, out MsiVersion previous, out string? e1);
        bool currentOk = MsiVersion.TryParse(currentText, out MsiVersion current, out string? e2);
        if (!previousOk || !currentOk)
        {
            Error(found, PatchCodes.VersionNotIncreased, $"The ProductVersion could not be compared ('{previousText}' to '{currentText}'): {e1 ?? e2}");
        }
        else if (current.CompareForUpgrade(previous) <= 0)
        {
            Error(found, PatchCodes.VersionNotIncreased,
                $"The version did not increase ({previous} to {current}). Windows Installer compares only the first three fields, so a minor upgrade patch needs a higher major, minor or build number than the baseline.");
        }
    }

    private static void CheckComponents(MsiSnapshot baseline, MsiSnapshot target, List<Diagnostic> found)
    {
        foreach (SnapComponent old in baseline.Components)
        {
            SnapComponent? now = target.Component(old.Id);
            if (now is null)
            {
                Error(found, PatchCodes.ComponentRemoved,
                    $"Component {old.Id} exists in the baseline but not in the target. A patch cannot remove a component; a removed one is left behind on the machine and breaks uninstall. Keep the component (empty it if needed) or ship a major upgrade.");
                continue;
            }

            if (baseline.KeyResource(old) != target.KeyResource(now))
            {
                Error(found, PatchCodes.KeyPathChanged,
                    $"The key path of component {old.Id} changed from '{baseline.KeyResource(old)}' to '{target.KeyResource(now)}'. Windows Installer uses the key path to detect the component, so the patch would orphan the installed one.");
            }
        }

        foreach (SnapFile file in baseline.Files)
        {
            SnapFile? now = target.Files.FirstOrDefault(f => f.Key.Equals(file.Key, StringComparison.OrdinalIgnoreCase));
            if (now is not null && !now.Component.Equals(file.Component, StringComparison.OrdinalIgnoreCase))
            {
                Error(found, PatchCodes.FileMoved,
                    $"File {baseline.FilePath(file)} moved from component {file.Component} to {now.Component}. Files cannot move between components in a patch because the component ownership is already recorded on the machine.");
            }
        }
    }

    private static void CheckSequences(
        MsiSnapshot baseline, MsiSnapshot target, Dictionary<string, int> baselineSequence, Dictionary<string, int> targetSequence, List<Diagnostic> found)
    {
        int highest = baselineSequence.Count == 0 ? 0 : baselineSequence.Values.Max();
        foreach (SnapFile file in target.Files)
        {
            if (baselineSequence.TryGetValue(file.Key, out int before))
            {
                if (targetSequence[file.Key] != before)
                {
                    Error(found, PatchCodes.ExistingFileSequence,
                        $"File {target.FilePath(file)} has sequence {targetSequence[file.Key]} in the target but {before} in the baseline. A patch keeps the baseline sequence numbers, so existing files must not be renumbered; new files must be added after the last existing one.");
                }
            }
            else if (targetSequence[file.Key] <= highest)
            {
                Error(found, PatchCodes.NewFileSequence,
                    $"New file {target.FilePath(file)} has sequence {targetSequence[file.Key]}, but the baseline already uses sequences up to {highest}. New files need a sequence after all existing ones, otherwise the patch cannot place them in its own media.");
            }
        }
    }

    private static Dictionary<string, int> FileSequences(string msi)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        using MsiDatabase db = MsiDatabase.OpenReadOnly(msi);
        foreach (MsiRecord r in db.Query("SELECT `File`, `Sequence` FROM `File`"))
        {
            using (r)
            {
                map[r.GetString(1) ?? ""] = int.TryParse(r.GetString(2), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;
            }
        }

        return map;
    }
}
