namespace Installo.Core.Build;

/// <summary>A file that goes into the cabinet, stored under its File table key.</summary>
/// <param name="SourcePath">Full path on disk.</param>
/// <param name="Key">File table key (the name inside the cabinet).</param>
internal sealed record CabEntry(string SourcePath, string Key);

/// <summary>Everything the writer needs to produce the MSI: table rows, cabinet content and summary information.</summary>
internal sealed class PackagePlan
{
    /// <summary>Name of the cabinet stream inside the MSI (the Media table says <c>#</c> plus this name).</summary>
    public const string CabinetStreamName = "installo.cab";

    /// <summary>All table rows.</summary>
    public required RowSet Rows { get; init; }

    /// <summary>Files for the cabinet, in File.Sequence order.</summary>
    public required IReadOnlyList<CabEntry> CabinetFiles { get; init; }

    /// <summary>Database and summary codepage.</summary>
    public required int Codepage { get; init; }

    /// <summary>Summary Template, for example <c>x64;1033</c>.</summary>
    public required string Template { get; init; }

    /// <summary>Summary WordCount (2, plus 8 for no-elevation packages).</summary>
    public required int WordCount { get; init; }

    /// <summary>Package code GUID (summary RevisionNumber), braced and upper case.</summary>
    public required string PackageCode { get; init; }

    /// <summary>Summary Subject.</summary>
    public required string Subject { get; init; }

    /// <summary>Summary Author.</summary>
    public required string Author { get; init; }

    /// <summary>Summary Comments.</summary>
    public string? Comments { get; init; }

    /// <summary>Fixed create and save time (SOURCE_DATE_EPOCH or a constant).</summary>
    public required DateTime Timestamp { get; init; }

    /// <summary>The instance property (for example INSTANCEID), or null when the package has no instances.</summary>
    public string? InstanceProperty { get; init; }

    /// <summary>Instance transforms to embed, in the order of the YAML list.</summary>
    public IReadOnlyList<InstanceTransformPlan> Instances { get; init; } = [];

    /// <summary>Wizard dialogs to write, or null for a package without UI tables.</summary>
    public Ui.UiOptions? Ui { get; init; }
}

/// <summary>A Directory row whose DefaultDir an instance transform changes.</summary>
/// <param name="Directory">Directory table key.</param>
/// <param name="DefaultDir">New DefaultDir (<c>short|long</c> name).</param>
internal sealed record InstanceDirectory(string Directory, string DefaultDir);

/// <summary>What one embedded instance transform changes. All values are decided by the planner; the writer only applies them.</summary>
/// <param name="Id">Instance id (value of the instance property).</param>
/// <param name="StorageName">Name of the substorage in the MSI (<c>id.mst</c>).</param>
/// <param name="ProductCode">New ProductCode.</param>
/// <param name="UpgradeCode">New UpgradeCode, so a major upgrade of one instance never removes another.</param>
/// <param name="ProductName">New ProductName.</param>
/// <param name="Directories">Install folder rows to rename.</param>
/// <param name="MenuFolder">New Start menu folder name (<c>short|long</c>), or null to keep it.</param>
internal sealed record InstanceTransformPlan(
    string Id,
    string StorageName,
    string ProductCode,
    string UpgradeCode,
    string ProductName,
    IReadOnlyList<InstanceDirectory> Directories,
    string? MenuFolder);
