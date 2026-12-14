using Installo.Core.Msi;

namespace Installo.Core.Patching;

/// <summary>A row of the <c>MsiPatchSequence</c> table: which patch family this patch belongs to and its order.</summary>
/// <param name="Family">Patch family name.</param>
/// <param name="ProductCode">Product code the row applies to (empty for all targets).</param>
/// <param name="Sequence">Sequence number, a version-like string; higher is newer.</param>
/// <param name="Attributes">1 means the patch is superseded by the sequence (supersedes older patches in the family).</param>
public sealed record PatchSequenceRow(string Family, string ProductCode, string Sequence, string Attributes);

/// <summary>What is stored in a patch package.</summary>
public sealed class PatchInfo
{
    /// <summary>Title (summary property 2).</summary>
    public string? Title { get; init; }

    /// <summary>Author, usually the manufacturer (summary property 4).</summary>
    public string? Manufacturer { get; init; }

    /// <summary>Description (summary Comments).</summary>
    public string? Description { get; init; }

    /// <summary>The patch code GUID.</summary>
    public string? PatchCode { get; init; }

    /// <summary>Patch codes this patch makes obsolete.</summary>
    public IReadOnlyList<string> ObsoletedPatches { get; init; } = [];

    /// <summary>ProductCodes the patch can be applied to.</summary>
    public IReadOnlyList<string> TargetProducts { get; init; } = [];

    /// <summary>Classification from the patch metadata: Update, Hotfix, Security Update and so on.</summary>
    public string? Classification { get; init; }

    /// <summary>All patch metadata properties.</summary>
    public IReadOnlyDictionary<string, string> Metadata { get; init; } = new Dictionary<string, string>();

    /// <summary>Rows of the patch sequence table.</summary>
    public IReadOnlyList<PatchSequenceRow> Sequence { get; init; } = [];
}

/// <summary>Reads a patch package (.msp) without applying it.</summary>
public static class PatchInspector
{
    /// <summary>Reads the summary information and the patch tables of <paramref name="msp"/>.</summary>
    public static PatchInfo Read(string msp)
    {
        using MsiDatabase db = MsiDatabase.OpenPatchReadOnly(msp);
        SummaryInformation summary = db.SummaryInfo;

        var metadata = new Dictionary<string, string>(StringComparer.Ordinal);
        if (db.TableExists("MsiPatchMetadata"))
        {
            foreach (MsiRecord r in db.Query("SELECT `Property`, `Value` FROM `MsiPatchMetadata`"))
            {
                using (r)
                {
                    metadata[r.GetString(1) ?? ""] = r.GetString(2) ?? "";
                }
            }
        }

        var sequence = new List<PatchSequenceRow>();
        if (db.TableExists("MsiPatchSequence"))
        {
            foreach (MsiRecord r in db.Query("SELECT `PatchFamily`, `ProductCode`, `Sequence`, `Attributes` FROM `MsiPatchSequence`"))
            {
                using (r)
                {
                    sequence.Add(new PatchSequenceRow(r.GetString(1) ?? "", r.GetString(2) ?? "", r.GetString(3) ?? "", r.GetString(4) ?? ""));
                }
            }
        }

        string[] revision = (summary.RevisionNumber ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return new PatchInfo
        {
            Title = metadata.GetValueOrDefault("DisplayName") ?? summary.Title,
            Manufacturer = metadata.GetValueOrDefault("ManufacturerName") ?? summary.Author,
            Description = metadata.GetValueOrDefault("Description") ?? summary.Comments,
            PatchCode = revision.Length > 0 ? revision[0] : null,
            ObsoletedPatches = revision.Skip(1).ToList(),
            TargetProducts = (summary.Template ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
            Classification = metadata.GetValueOrDefault("Classification"),
            Metadata = metadata,
            Sequence = sequence,
        };
    }
}
