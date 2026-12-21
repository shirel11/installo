namespace Installo.Core.Model;

/// <summary>A patch (.msp) built from the package against released MSIs (YAML <c>patch:</c>).</summary>
/// <param name="Baselines">The released MSIs the patch updates (target images), relative to the YAML file.</param>
public sealed record PatchSpec(IReadOnlyList<string> Baselines)
{
    /// <summary>Output path relative to the YAML file; null writes <c>&lt;msi name&gt;.msp</c> next to the MSI.</summary>
    public string? Output { get; init; }

    /// <summary>Patch family (PatchSequence.PatchFamily): the patches that sequence and supersede each other.</summary>
    public string Family { get; init; } = "InstalloPatch";

    /// <summary>Order of the patch in its family (a version such as 1.1.0); null uses the product version.</summary>
    public string? Sequence { get; init; }

    /// <summary>True when the patch replaces the earlier patches of its family (cumulative).</summary>
    public bool Supersede { get; init; } = true;

    /// <summary>Update, Hotfix, Security Update, Critical Update, Service Pack or Update Rollup.</summary>
    public string Classification { get; init; } = "Update";

    /// <summary>Rewrite the target ProductCode to the baseline one (small update instead of minor upgrade).</summary>
    public bool AlignProductCode { get; init; }

    /// <summary>Users can uninstall the patch.</summary>
    public bool AllowRemoval { get; init; } = true;

    /// <summary>Title in Programs and Features.</summary>
    public string? DisplayName { get; init; }

    /// <summary>Description.</summary>
    public string? Description { get; init; }

    /// <summary>Link shown for the patch.</summary>
    public string? MoreInfoUrl { get; init; }
}

/// <summary>A transform (.mst) built from the package (YAML <c>transforms:</c>).</summary>
/// <param name="Name">File name without extension; the transform is written next to the MSI.</param>
public sealed record TransformSpec(string Name)
{
    /// <summary>exact, family or any (see <c>installo transform --applies-to</c>).</summary>
    public string AppliesTo { get; init; } = "exact";

    /// <summary>Public properties to set; an empty value removes the property.</summary>
    public IReadOnlyDictionary<string, string> Properties { get; init; } = new SortedDictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Feature install levels by feature id: 0 disables a feature, 1 installs it by default.</summary>
    public IReadOnlyDictionary<string, int> Features { get; init; } = new SortedDictionary<string, int>(StringComparer.Ordinal);

    /// <summary>Registry values to add or change.</summary>
    public IReadOnlyList<TransformRegistryValue> SetRegistry { get; init; } = [];

    /// <summary>Registry values of the package to remove.</summary>
    public IReadOnlyList<TransformRegistryValue> RemoveRegistry { get; init; } = [];

    /// <summary>Shortcut names of the package to remove.</summary>
    public IReadOnlyList<string> RemoveShortcuts { get; init; } = [];

    /// <summary>Installed files (relative path below the install folder, or a file name) that are no longer installed.</summary>
    public IReadOnlyList<string> DisableFiles { get; init; } = [];
}

/// <summary>A registry value changed by a transform.</summary>
/// <param name="Root">HKLM, HKCU, HKCR, HKU or HKMU (per-machine or per-user, like the package).</param>
/// <param name="Key">Key path.</param>
/// <param name="Name">Value name; null for the default value.</param>
/// <param name="Value">Data, in Registry table format (#123 for a DWORD); ignored when removing.</param>
public sealed record TransformRegistryValue(string Root, string Key, string? Name, string? Value);
