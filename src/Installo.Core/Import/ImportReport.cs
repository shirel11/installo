using System.Globalization;
using System.Text;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Import;

/// <summary>How well one piece of the source mapped to Installo.</summary>
public enum ImportStatus
{
    /// <summary>Mapped one to one.</summary>
    Mapped,
    /// <summary>Mapped, but the result behaves slightly differently or needs a check.</summary>
    Approximated,
    /// <summary>Could not be mapped; the source behaviour is missing from the YAML.</summary>
    Unmapped,
}

/// <summary>One finding of an import.</summary>
/// <param name="Status">How well it mapped.</param>
/// <param name="Area">Group in the report, for example "Files" or "Custom actions".</param>
/// <param name="Message">What it was and what happened to it.</param>
/// <param name="Where">Where it was found: a WiX file and line or an MSI table row; null when it concerns the whole package.</param>
/// <param name="Suggestion">What to do in Installo instead (for approximated and unmapped items).</param>
/// <param name="Source">The same location as a diagnostic location, for WiX sources.</param>
public sealed record ImportItem(
    ImportStatus Status,
    string Area,
    string Message,
    string? Where = null,
    string? Suggestion = null,
    SourceLocation? Source = null);

/// <summary>Everything an import produced.</summary>
/// <param name="Yaml">The generated installo.yaml text; empty when the import failed.</param>
/// <param name="Report">The generated import-report.md text.</param>
/// <param name="Project">The imported project, or null when the import failed.</param>
/// <param name="Items">Findings in source order.</param>
/// <param name="Diagnostics">Diagnostics (INS9xxx) for the console, in source order.</param>
public sealed record ImportResult(
    string Yaml,
    string Report,
    InstalloProject? Project,
    IReadOnlyList<ImportItem> Items,
    IReadOnlyList<Diagnostic> Diagnostics)
{
    /// <summary>True when the import produced a YAML file (no error diagnostics).</summary>
    public bool Success => Diagnostics.All(d => d.Severity != Severity.Error) && Yaml.Length > 0;
}

/// <summary>Collects findings and diagnostics while an import runs, and renders the Markdown report.</summary>
internal sealed class ImportLog
{
    private readonly List<ImportItem> _items = [];
    private readonly List<Diagnostic> _diagnostics = [];
    private readonly HashSet<string> _once = new(StringComparer.Ordinal);

    public IReadOnlyList<ImportItem> Items => _items;

    public IReadOnlyList<Diagnostic> Diagnostics => _diagnostics;

    public void Mapped(string area, string message, string? where = null, SourceLocation? source = null) =>
        _items.Add(new ImportItem(ImportStatus.Mapped, area, message, where, null, source));

    public void Approximated(string area, string message, string? suggestion = null, string? where = null, SourceLocation? source = null)
    {
        _items.Add(new ImportItem(ImportStatus.Approximated, area, message, where, suggestion, source));
        _diagnostics.Add(new Diagnostic(ImportCodes.Approximated, Severity.Warning, Combine(area, message, suggestion), source));
    }

    public void Unmapped(string area, string message, string? suggestion = null, string? where = null, SourceLocation? source = null)
    {
        _items.Add(new ImportItem(ImportStatus.Unmapped, area, message, where, suggestion, source));
        _diagnostics.Add(new Diagnostic(ImportCodes.NotMapped, Severity.Warning, Combine(area, message, suggestion), source));
    }

    public void Add(string code, Severity severity, string message, SourceLocation? location = null) =>
        _diagnostics.Add(new Diagnostic(code, severity, message, location));

    /// <summary>Adds a diagnostic only once per distinct key.</summary>
    public void AddOnce(string key, string code, Severity severity, string message, SourceLocation? location = null)
    {
        if (_once.Add(code + "|" + key))
        {
            Add(code, severity, message, location);
        }
    }

    private static string Combine(string area, string message, string? suggestion) =>
        $"{area}: {message}" + (suggestion is null ? "" : $" {suggestion}");

    /// <summary>Renders the Markdown report.</summary>
    /// <param name="sourceDescription">One line describing what was imported, for example the WiX file names.</param>
    /// <param name="yamlName">File name of the generated YAML.</param>
    /// <param name="title">Heading of the report.</param>
    public string Render(string sourceDescription, string yamlName, string title = "Import report")
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        sb.AppendLine("# " + title);
        sb.AppendLine();
        sb.AppendLine($"- Source: {sourceDescription}");
        sb.AppendLine($"- Generated: `{yamlName}`");
        sb.AppendLine();
        var mapped = _items.Count(i => i.Status == ImportStatus.Mapped);
        var approx = _items.Count(i => i.Status == ImportStatus.Approximated);
        var unmapped = _items.Count(i => i.Status == ImportStatus.Unmapped);
        sb.AppendLine("| Result | Count |");
        sb.AppendLine("|---|---|");
        sb.AppendLine(inv, $"| Mapped cleanly | {mapped} |");
        sb.AppendLine(inv, $"| Approximated, please check | {approx} |");
        sb.AppendLine(inv, $"| Could not be mapped | {unmapped} |");
        sb.AppendLine();

        AppendSection(sb, "Could not be mapped", ImportStatus.Unmapped,
            "These parts of the source have no equivalent in the generated YAML. Decide for each one how to cover it.");
        AppendSection(sb, "Approximated", ImportStatus.Approximated,
            "These parts were mapped, but the result is not identical. Review them before you ship.");
        AppendSection(sb, "Mapped cleanly", ImportStatus.Mapped, null);
        return sb.ToString();
    }

    private void AppendSection(StringBuilder sb, string title, ImportStatus status, string? intro)
    {
        var items = _items.Where(i => i.Status == status).ToList();
        sb.AppendLine($"## {title}");
        sb.AppendLine();
        if (items.Count == 0)
        {
            sb.AppendLine("Nothing.");
            sb.AppendLine();
            return;
        }

        if (intro is not null)
        {
            sb.AppendLine(intro);
            sb.AppendLine();
        }

        foreach (var group in items.GroupBy(i => i.Area))
        {
            sb.AppendLine($"### {group.Key} ({group.Count()})");
            sb.AppendLine();
            foreach (var item in group)
            {
                var where = item.Where is null ? "" : $"`{item.Where}`: ";
                sb.AppendLine($"- {where}{item.Message}");
                if (item.Suggestion is not null)
                {
                    sb.AppendLine($"  - Installo: {item.Suggestion}");
                }
            }

            sb.AppendLine();
        }
    }
}
