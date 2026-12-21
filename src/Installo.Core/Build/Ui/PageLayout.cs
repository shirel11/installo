using System.Text.RegularExpressions;
using Installo.Core.Model;

namespace Installo.Core.Build.Ui;

/// <summary>
/// Geometry and conditions of the custom pages in the classic (MSI table) wizard. Shared by the dialog generator and
/// by the builder, which uses it to reject pages that do not fit and conditions that exceed the column length.
/// </summary>
internal static partial class PageLayout
{
    /// <summary>Most radio buttons a choice field shows before it becomes a drop-down list.</summary>
    public const int MaxRadioOptions = 4;

    /// <summary>Longest value of a <c>Condition</c> column.</summary>
    public const int MaxConditionLength = 255;

    /// <summary>Y of the first row (below the banner).</summary>
    public const int Top = 56;

    /// <summary>Lowest usable Y (the bottom line is at 234).</summary>
    public const int Bottom = 228;

    /// <summary>X and width of the label column and of the input column.</summary>
    public const int LabelX = 20;
    public const int LabelWidth = 106;
    public const int InputX = 130;
    public const int InputWidth = 220;
    public const int RowGap = 7;
    public const int EditHeight = 17;
    public const int RadioHeight = 18;
    public const int HintHeight = 12;

    /// <summary>True when the field is shown as a group of radio buttons.</summary>
    public static bool UsesRadios(FieldSpec field) =>
        field.Type == FieldType.Choice && field.Options is { Count: > 0 and <= MaxRadioOptions };

    /// <summary>Height of the control column of a field, without the gap to the next row.</summary>
    public static int ControlHeight(FieldSpec field) => field.Type switch
    {
        FieldType.Choice when UsesRadios(field) => RadioHeight * field.Options!.Count,
        FieldType.Checkbox => RadioHeight,
        _ => EditHeight,
    };

    /// <summary>Height of a whole row: the control, an optional hint line and the gap.</summary>
    public static int RowHeight(FieldSpec field) =>
        ControlHeight(field) + (string.IsNullOrWhiteSpace(field.Hint) ? 0 : HintHeight) + RowGap;

    /// <summary>Height of one line of text in the classic dialog.</summary>
    public const int TextLineHeight = 11;

    /// <summary>Characters that fit on one line of a 330 unit wide text control (a cautious estimate).</summary>
    public const int TextCharsPerLine = 62;

    /// <summary>Height of a text row: its lines, without the gap to the next row.</summary>
    public static int TextHeight(string text) =>
        TextLineHeight * text.Split('\n').Sum(line => Math.Max(1, (line.Length + TextCharsPerLine - 1) / TextCharsPerLine));

    /// <summary>Height of a whole row of the classic dialog, including the gap.</summary>
    public static int RowHeight(PageRow row) => row.Field is { } field ? RowHeight(field) : TextHeight(row.Text ?? string.Empty) + RowGap;

    /// <summary>Total height of the rows of a page.</summary>
    public static int Height(PageSpec page) => Rows(page).Sum(RowHeight);

    /// <summary>True when the rows fit between the banner and the bottom line.</summary>
    public static bool Fits(PageSpec page) => Top + Height(page) - RowGap <= Bottom;

    /// <summary>
    /// The rows of the classic dialog of a page, top to bottom. A page of fields gives one row per field. A page of blocks
    /// follows <c>docs/ui-blocks.md</c>: text, group headings and link addresses become text rows, fields stay fields, columns
    /// are stacked, and images, spacers and actions are skipped. A condition on a group or column applies to everything inside.
    /// </summary>
    public static IReadOnlyList<PageRow> Rows(PageSpec page)
    {
        var rows = new List<PageRow>();
        if (page.Blocks is null)
        {
            rows.AddRange(page.Fields.Select(f => new PageRow(f, null, false, f.When)));
        }
        else
        {
            AddRows(rows, page.Blocks, null);
        }

        return rows;
    }

    private static void AddRows(List<PageRow> rows, IEnumerable<BlockSpec> blocks, string? inherited)
    {
        foreach (var block in blocks)
        {
            var when = And(inherited, block.When);
            switch (block.Kind)
            {
                case BlockKind.Text:
                    rows.Add(new PageRow(null, block.Text, block.Style == "heading", when));
                    break;
                case BlockKind.Field:
                    rows.Add(new PageRow(block.Field, null, false, And(inherited, block.Field!.When)));
                    break;
                case BlockKind.Link:
                    rows.Add(new PageRow(null, $"{block.Text}: {block.Url}", false, when));
                    break;
                case BlockKind.Callout:
                    rows.Add(new PageRow(null, string.IsNullOrEmpty(block.Title) ? block.Text : $"{block.Title}: {block.Text}", false, when));
                    break;
                case BlockKind.List:
                    rows.Add(new PageRow(null, string.Join("\n", block.Items.Select((item, i) => (block.Marker == "number" ? $"{i + 1}. " : "- ") + item)), false, when));
                    break;
                case BlockKind.Group:
                    if (!string.IsNullOrEmpty(block.Text))
                    {
                        rows.Add(new PageRow(null, block.Text, true, when));
                    }

                    AddRows(rows, block.Blocks, when);
                    break;
                case BlockKind.Columns:
                    foreach (var column in block.Columns)
                    {
                        AddRows(rows, column, when);
                    }

                    break;
                default: // image, spacer, action, part, button and divider have no classic control
                    break;
            }
        }
    }

    private static string? And(string? a, string? b) =>
        string.IsNullOrEmpty(a) ? (string.IsNullOrEmpty(b) ? null : b) : string.IsNullOrEmpty(b) ? a : $"({a}) AND ({b})";

    /// <summary>
    /// The classic dialogs of a page. A page that fits gives itself. A page of blocks that is too tall is split into consecutive
    /// parts (ids <c>Id_2</c>, <c>Id_3</c>, titles with " (2)", " (3)", the same <c>when</c>), breaking only between rows, so a field
    /// or a choice is never cut, and a heading is kept with the row after it. Returns null when the page cannot be shown: a
    /// page of plain fields that is too tall (it must be split by hand), or a single row that alone does not fit.
    /// </summary>
    public static IReadOnlyList<PageSpec>? ClassicPages(PageSpec page)
    {
        if (Fits(page))
        {
            return [page];
        }

        if (page.Blocks is null)
        {
            return null;
        }

        var parts = new List<List<PageRow>> { new() };
        var height = 0;
        foreach (var row in Rows(page))
        {
            var rowHeight = RowHeight(row);
            if (Top + rowHeight - RowGap > Bottom)
            {
                return null;
            }

            var current = parts[^1];
            if (current.Count > 0 && Top + height + rowHeight - RowGap > Bottom)
            {
                var carried = new List<PageRow>();
                if (current.Count > 1 && current[^1] is { Field: null, Bold: true } heading)
                {
                    current.RemoveAt(current.Count - 1);
                    carried.Add(heading);
                }

                parts.Add(carried);
                height = carried.Sum(RowHeight);
            }

            parts[^1].Add(row);
            height += rowHeight;
        }

        return [.. parts.Select((rows, i) => i == 0 ? Part(page, rows, page.Id, page.Title) : Part(page, rows, $"{page.Id}_{i + 1}", $"{page.Title} ({i + 1})"))];
    }

    private static PageSpec Part(PageSpec page, List<PageRow> rows, string id, string title)
    {
        var blocks = rows.Select(r => r.Field is { } f
            ? new BlockSpec(BlockKind.Field) { Field = f with { When = r.When } }
            : new BlockSpec(BlockKind.Text) { Text = r.Text, Style = r.Bold ? "heading" : "body", When = r.When }).ToList();
        return page with { Id = id, Title = title, Blocks = blocks, Fields = [.. rows.Where(r => r.Field is not null).Select(r => r.Field!)], Actions = [] };
    }

    /// <summary>
    /// Condition under which a page is shown: only for new installs (values entered here are not remembered, so the
    /// maintenance flow skips the page) and when the page's own <c>when</c> holds.
    /// </summary>
    public static string EffectiveWhen(PageSpec page) =>
        string.IsNullOrWhiteSpace(page.When) ? "NOT Installed" : $"NOT Installed AND ({page.When})";

    /// <summary>Condition that disables Next because a visible required field is empty, or null when no field is required.</summary>
    public static string? IncompleteCondition(PageSpec page)
    {
        var terms = new List<string>();
        foreach (var row in Rows(page).Where(r => r.Field is { Required: true }))
        {
            var field = row.Field!;
            var empty = field.Type == FieldType.Checkbox ? $"{field.Id} <> \"1\"" : $"{field.Id} = \"\"";
            terms.Add(string.IsNullOrWhiteSpace(row.When) ? empty : $"(({row.When}) AND {empty})");
        }

        return terms.Count == 0 ? null : string.Join(" OR ", terms);
    }

    /// <summary>
    /// The longest condition the dialog generator writes for this set of pages (navigation conditions chain the negated
    /// conditions of the pages skipped before the target). Used to report a condition that is too long.
    /// </summary>
    public static int LongestRouteCondition(IReadOnlyList<PageSpec> pages)
    {
        var longest = 0;
        var negated = new List<string>();
        foreach (var page in pages)
        {
            if (negated.Contains("NOT (" + EffectiveWhen(page) + ")"))
            {
                continue;
            }

            longest = Math.Max(longest, (Combine(null, EffectiveWhen(page), negated)?.Length ?? 0));
            negated.Add("NOT (" + EffectiveWhen(page) + ")");
        }

        longest = Math.Max(longest, (Combine("NOT Installed", null, negated)?.Length ?? 0));
        negated.Clear();
        for (var i = pages.Count - 1; i >= 0; i--)
        {
            if (negated.Contains("NOT (" + EffectiveWhen(pages[i]) + ")"))
            {
                continue;
            }

            longest = Math.Max(longest, (Combine(null, EffectiveWhen(pages[i]), negated)?.Length ?? 0));
            negated.Add("NOT (" + EffectiveWhen(pages[i]) + ")");
        }

        return Math.Max(longest, (Combine("NOT Installed", null, negated)?.Length ?? 0));
    }

    /// <summary>Joins the parts with AND (the page condition goes in parentheses). Null parts are skipped; null when nothing is left.</summary>
    public static string? Combine(string? baseCondition, string? when, IReadOnlyList<string> negatedEarlier)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(baseCondition))
        {
            parts.Add(baseCondition);
        }

        if (!string.IsNullOrEmpty(when))
        {
            parts.Add("(" + when + ")");
        }

        parts.AddRange(negatedEarlier);
        return parts.Count == 0 ? null : string.Join(" AND ", parts);
    }

    /// <summary>Escapes square brackets so that formatted columns show them literally.</summary>
    public static string EscapeFormatted(string text) =>
        Brackets().Replace(text, m => m.Value == "[" ? "[\\[]" : "[\\]]");

    [GeneratedRegex(@"[\[\]]")]
    private static partial Regex Brackets();
}

/// <summary>One row of the classic dialog of a page: an input, or a line of text.</summary>
/// <param name="Field">The input, or null for a text row.</param>
/// <param name="Text">Text of a text row.</param>
/// <param name="Bold">True when the text is a heading.</param>
/// <param name="When">Condition under which the row is shown (the field's own plus those of the groups around it), or null.</param>
internal sealed record PageRow(FieldSpec? Field, string? Text, bool Bold, string? When);
