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

    /// <summary>Total height of the fields of a page.</summary>
    public static int Height(PageSpec page) => page.Fields.Sum(RowHeight);

    /// <summary>True when the fields fit between the banner and the bottom line.</summary>
    public static bool Fits(PageSpec page) => Top + Height(page) - RowGap <= Bottom;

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
        foreach (var field in page.Fields.Where(f => f.Required))
        {
            var empty = field.Type == FieldType.Checkbox ? $"{field.Id} <> \"1\"" : $"{field.Id} = \"\"";
            terms.Add(string.IsNullOrWhiteSpace(field.When) ? empty : $"(({field.When}) AND {empty})");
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
            longest = Math.Max(longest, (Combine(null, EffectiveWhen(page), negated)?.Length ?? 0));
            negated.Add("NOT (" + EffectiveWhen(page) + ")");
        }

        longest = Math.Max(longest, (Combine("NOT Installed", null, negated)?.Length ?? 0));
        negated.Clear();
        for (var i = pages.Count - 1; i >= 0; i--)
        {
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
