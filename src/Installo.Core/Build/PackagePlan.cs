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

    /// <summary>Wizard dialogs to write, or null for a package without UI tables.</summary>
    public Ui.UiOptions? Ui { get; init; }
}
