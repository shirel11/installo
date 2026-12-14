using System.Text;
using Installo.Core.Diagnostics;
using Installo.Core.Msi;

namespace Installo.Core.Lint;

/// <summary>Renders a Markdown summary of the differences between two MSI packages and the upgrade guard findings.</summary>
public static class UpgradeReport
{
    /// <summary>Builds the report for <paramref name="previousMsi"/> to <paramref name="currentMsi"/> including the given diagnostics.</summary>
    public static string ToMarkdown(string previousMsi, string currentMsi, IReadOnlyList<Diagnostic> diagnostics)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(previousMsi);
        ArgumentException.ThrowIfNullOrWhiteSpace(currentMsi);
        ArgumentNullException.ThrowIfNull(diagnostics);

        var sb = new StringBuilder();
        sb.AppendLine("# Upgrade report").AppendLine();

        MsiSnapshot prev, cur;
        try
        {
            prev = MsiSnapshot.Load(previousMsi);
            cur = MsiSnapshot.Load(currentMsi);
        }
        catch (MsiException ex)
        {
            sb.AppendLine($"The MSI files could not be read: {ex.Message}").AppendLine();
            AppendDiagnostics(sb, diagnostics);
            return sb.ToString();
        }

        sb.AppendLine($"- Previous: `{Path.GetFileName(previousMsi)}` version {prev.Prop("ProductVersion")}");
        sb.AppendLine($"- Current: `{Path.GetFileName(currentMsi)}` version {cur.Prop("ProductVersion")}");
        sb.AppendLine($"- Errors: {diagnostics.Count(d => d.Severity == Severity.Error)}, warnings: {diagnostics.Count(d => d.Severity == Severity.Warning)}").AppendLine();

        AppendDiagnostics(sb, diagnostics);
        AppendFiles(sb, prev, cur);
        AppendComponents(sb, prev, cur);
        return sb.ToString();
    }

    private static void AppendDiagnostics(StringBuilder sb, IReadOnlyList<Diagnostic> diagnostics)
    {
        sb.AppendLine("## Findings").AppendLine();
        if (diagnostics.Count == 0)
        {
            sb.AppendLine("No upgrade problems found.").AppendLine();
            return;
        }

        sb.AppendLine("| Code | Severity | Message |").AppendLine("|---|---|---|");
        foreach (var d in diagnostics)
        {
            sb.AppendLine($"| {d.Code} | {d.Severity} | {Cell(d.Message)} |");
        }

        sb.AppendLine();
    }

    private static void AppendFiles(StringBuilder sb, MsiSnapshot prev, MsiSnapshot cur)
    {
        var oldFiles = prev.Files.GroupBy(prev.FilePath, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var newFiles = cur.Files.GroupBy(cur.FilePath, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var added = newFiles.Keys.Where(k => !oldFiles.ContainsKey(k)).Order(StringComparer.OrdinalIgnoreCase).ToList();
        var removed = oldFiles.Keys.Where(k => !newFiles.ContainsKey(k)).Order(StringComparer.OrdinalIgnoreCase).ToList();
        var changed = newFiles.Keys.Where(k => oldFiles.TryGetValue(k, out var o) && Differs(o, newFiles[k])).Order(StringComparer.OrdinalIgnoreCase).ToList();

        sb.AppendLine("## Files").AppendLine();
        sb.AppendLine($"Added: {added.Count}, removed: {removed.Count}, changed: {changed.Count}, unchanged: {newFiles.Count - added.Count - changed.Count}").AppendLine();
        List(sb, "Added", added.Select(k => $"`{k}`"));
        List(sb, "Removed", removed.Select(k => $"`{k}`"));
        List(sb, "Changed", changed.Select(k => $"`{k}` ({Describe(oldFiles[k])} to {Describe(newFiles[k])})"));
    }

    private static bool Differs(SnapFile a, SnapFile b) => a.Size != b.Size || a.Version != b.Version || a.Hash != b.Hash;

    private static string Describe(SnapFile f) => f.Version is null ? $"{f.Size} bytes" : $"version {f.Version}, {f.Size} bytes";

    private static void AppendComponents(StringBuilder sb, MsiSnapshot prev, MsiSnapshot cur)
    {
        var oldIds = prev.Components.Where(c => c.Guid is not null).GroupBy(c => c.Guid!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var newIds = cur.Components.Where(c => c.Guid is not null).GroupBy(c => c.Guid!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var added = newIds.Where(p => !oldIds.ContainsKey(p.Key)).Select(p => $"`{p.Key}` {cur.KeyResource(p.Value)}").Order(StringComparer.Ordinal).ToList();
        var removed = oldIds.Where(p => !newIds.ContainsKey(p.Key)).Select(p => $"`{p.Key}` {prev.KeyResource(p.Value)}").Order(StringComparer.Ordinal).ToList();
        var changed = newIds.Where(p => oldIds.TryGetValue(p.Key, out var o)
                && (!prev.KeyResource(o).Equals(cur.KeyResource(p.Value), StringComparison.OrdinalIgnoreCase)
                    || !prev.DirPath(o.Directory).Equals(cur.DirPath(p.Value.Directory), StringComparison.OrdinalIgnoreCase)))
            .Select(p => $"`{p.Key}` {prev.KeyResource(oldIds[p.Key])} to {cur.KeyResource(p.Value)}").Order(StringComparer.Ordinal).ToList();

        sb.AppendLine("## Components").AppendLine();
        sb.AppendLine($"Added: {added.Count}, removed: {removed.Count}, changed: {changed.Count}").AppendLine();
        List(sb, "Added", added);
        List(sb, "Removed", removed);
        List(sb, "Changed", changed);
    }

    private static void List(StringBuilder sb, string title, IEnumerable<string> items)
    {
        var list = items.ToList();
        if (list.Count == 0)
        {
            return;
        }

        sb.AppendLine($"**{title}**").AppendLine();
        foreach (var item in list)
        {
            sb.AppendLine($"- {item}");
        }

        sb.AppendLine();
    }

    private static string Cell(string text) => text.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
}
