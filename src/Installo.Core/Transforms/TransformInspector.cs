using Installo.Core.Diagnostics;
using Installo.Core.Msi;
using Installo.Core.Validation;

namespace Installo.Core.Transforms;

/// <summary>One row-level change a transform makes.</summary>
/// <param name="Table">The table.</param>
/// <param name="Column">The changed column, or INSERT, DELETE, CREATE or DROP for whole rows and tables.</param>
/// <param name="Row">The primary key of the row, tab separated when it has several columns.</param>
/// <param name="Data">The new value (empty for deletions).</param>
/// <param name="Current">The value before the transform (empty for insertions).</param>
public sealed record TransformChange(string Table, string Column, string Row, string Data, string Current);

/// <summary>Applies transforms to temporary copies: shows what they change and validates the result.</summary>
public static class TransformInspector
{
    // MSITRANSFORM_ERROR_* flags: ignore add-existing-row, delete-missing-row, add-existing-table, delete-missing-table,
    // update-missing-row and codepage change, so that every row is listed even if it does not apply cleanly.
    private const int SuppressRowErrors = 1 | 2 | 4 | 8 | 16 | 32;
    private const int ViewTransform = 256;

    /// <summary>Lists the changes <paramref name="mst"/> makes to <paramref name="msi"/>, without touching either file.</summary>
    public static IReadOnlyList<TransformChange> Show(string msi, string mst)
    {
        string work = NewWorkDir();
        try
        {
            string copy = CopyTo(msi, work);
            using MsiDatabase db = MsiDatabase.OpenTransact(copy);
            MsiException.ThrowIfFailed(
                TransformNative.MsiDatabaseApplyTransform(db.Handle, mst, SuppressRowErrors | ViewTransform),
                "MsiDatabaseApplyTransform");
            var changes = new List<TransformChange>();
            foreach (MsiRecord r in db.Query("SELECT `Table`, `Column`, `Row`, `Data`, `Current` FROM `_TransformView`"))
            {
                using (r)
                {
                    changes.Add(new TransformChange(
                        r.GetString(1) ?? "", r.GetString(2) ?? "", (r.GetString(3) ?? "").Replace('\t', '|'), r.GetString(4) ?? "", r.GetString(5) ?? ""));
                }
            }

            return changes;
        }
        finally
        {
            Cleanup(work);
        }
    }

    /// <summary>What a transform says about the products it applies to, read from its summary information.</summary>
    /// <param name="ValidationFlags">MSITRANSFORM_VALIDATE_* bits that Windows Installer checks before applying it during an install.</param>
    /// <param name="ErrorFlags">MSITRANSFORM_ERROR_* bits that are tolerated while applying it.</param>
    /// <param name="Target">Platform and language of the product it was made for (summary Template).</param>
    /// <param name="Codes">Product codes and versions it was made from and for (summary Revision number).</param>
    public sealed record TransformInfo(int ValidationFlags, int ErrorFlags, string? Target, string? Codes)
    {
        /// <summary>True when Windows Installer checks the ProductCode before applying the transform.</summary>
        public bool ChecksProductCode => (ValidationFlags & 2) != 0;

        /// <summary>True when it checks the UpgradeCode.</summary>
        public bool ChecksUpgradeCode => (ValidationFlags & 2048) != 0;

        /// <summary>True when it checks the version of the product.</summary>
        public bool ChecksVersion => (ValidationFlags & (8 | 16 | 32)) != 0;
    }

    /// <summary>Reads the validation settings stored in a transform file.</summary>
    public static TransformInfo ReadInfo(string mst)
    {
        MsiException.ThrowIfFailed(NativeMethods.MsiGetSummaryInformation(new MsiHandle(), mst, 0, out uint raw), "MsiGetSummaryInformation");
        using var summary = new SummaryInformation(MsiHandle.FromRaw(raw), false);
        int flags = summary.CharCount ?? 0;
        return new TransformInfo((flags >> 16) & 0xFFFF, flags & 0xFFFF, summary.Template, summary.RevisionNumber);
    }

    /// <summary>Applies <paramref name="mst"/> to a temporary copy of <paramref name="msi"/> and returns the copy's path inside <paramref name="work"/>.</summary>
    public static string ApplyToCopy(string msi, string mst, string work)
    {
        string copy = CopyTo(msi, work);
        using (MsiDatabase db = MsiDatabase.OpenTransact(copy))
        {
            MsiException.ThrowIfFailed(TransformNative.MsiDatabaseApplyTransform(db.Handle, mst, 0), "MsiDatabaseApplyTransform");
            db.Commit();
        }

        return copy;
    }

    /// <summary>Applies the transform to a temp copy, then runs ICE on the transformed database (nothing is installed).</summary>
    public static IReadOnlyList<Diagnostic> ValidateWithIce(string msi, string mst, string? cubPath = null, IEnumerable<string>? suppress = null)
    {
        string work = NewWorkDir();
        try
        {
            string transformed;
            try
            {
                transformed = ApplyToCopy(msi, mst, work);
            }
            catch (MsiException ex)
            {
                return [new Diagnostic(TransformCodes.ApplyFailed, Severity.Error, $"The transform could not be applied to {Path.GetFileName(msi)}: {ex.Message}")];
            }

            try
            {
                return IceValidator.Validate(transformed, cubPath, includeInfo: false, suppress);
            }
            catch (FileNotFoundException ex)
            {
                return [new Diagnostic(TransformCodes.ValidationUnavailable, Severity.Warning, "ICE validation of the transformed package was skipped. " + ex.Message)];
            }
        }
        finally
        {
            Cleanup(work);
        }
    }

    private static string NewWorkDir()
    {
        string work = Path.Combine(Path.GetTempPath(), "installo-mstv-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        return work;
    }

    private static string CopyTo(string msi, string work)
    {
        string copy = Path.Combine(work, "package.msi");
        File.Copy(msi, copy, true);
        File.SetAttributes(copy, FileAttributes.Normal);
        return copy;
    }

    private static void Cleanup(string work)
    {
        try
        {
            Directory.Delete(work, true);
        }
        catch (IOException)
        {
        }
    }
}
