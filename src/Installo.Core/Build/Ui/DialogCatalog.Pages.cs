using Installo.Core.Model;
using static Installo.Core.Build.Ui.UiAttributes;

namespace Installo.Core.Build.Ui;

// Custom wizard pages (YAML 'pages:') as classic dialogs.
//
// Classic mode runs inside the Windows Installer UI engine, which has no code hook for validation. It therefore supports
// what the tables can express: required fields (Next is disabled while a visible required field is empty), conditional
// pages and fields (ControlEvent and ControlCondition expressions), radio buttons, combo boxes, check boxes, password
// edits and the browse dialog. Pattern, number and port range checks and the test buttons exist only in the modern UI.
internal sealed partial class DialogCatalog
{
    /// <summary>Prefix of the dialog name of a custom page.</summary>
    public const string PageDialogPrefix = "PageDlg_";

    /// <summary>Dialog name of a custom page.</summary>
    public static string PageDialogName(PageSpec page) => PageDialogPrefix + page.Id;

    /// <summary>
    /// Wires a navigation button to the next (step 1) or previous (step -1) dialog. Pages with a condition are skipped when it
    /// does not hold: one NewDialog event per candidate, each with a condition that excludes the candidates before it.
    /// Without custom pages this writes the single unconditional event of a fixed wizard.
    /// </summary>
    private void Route(DialogSpec d, string control, string from, int step, string? baseCondition = null, int? ordering = null)
    {
        var index = _pages.IndexOf(from);
        var negated = new List<string>();
        while (true)
        {
            index += step;
            var target = _pages[index];
            var page = _customPages.FirstOrDefault(p => PageDialogName(p) == target);
            var when = page is null ? null : PageLayout.EffectiveWhen(page);
            if (when is not null && negated.Contains("NOT (" + when + ")"))
            {
                continue; // the parts of a split page share one condition: this one cannot hold when the part before it was skipped
            }

            d.Event(control, "NewDialog", target, PageLayout.Combine(baseCondition, when, negated), ordering);
            if (when is null)
            {
                return;
            }

            negated.Add("NOT (" + when + ")");
        }
    }

    private DialogSpec CustomPage(PageSpec page)
    {
        var name = PageDialogName(page);
        var d = new DialogSpec(name, DialogSpec.Width, DialogSpec.Height, DlgStandard, Title);
        d.Bitmap("BannerBitmap", 0, 0, 370, 44, BannerBinary);
        d.Label("Title", 15, 6, 340, 17, "HeadingFont", PageLayout.EscapeFormatted(page.Title), Transparent | NoPrefix);
        d.Label("Description", 25, 24, 320, 14, "DescFont", PageLayout.EscapeFormatted(page.Description ?? string.Empty), Transparent | NoPrefix);
        d.Line("BannerLine", 0, 44, 370);

        var y = PageLayout.Top;
        var textIndex = 0;
        foreach (var row in PageLayout.Rows(page))
        {
            if (row.Field is { } field)
            {
                AddField(d, field, y, row.When);
            }
            else
            {
                AddText(d, row, ++textIndex, y);
            }

            y += PageLayout.RowHeight(row);
        }

        Navigation(d);
        Route(d, "Back", name, -1);
        Route(d, "Next", name, 1);
        if (PageLayout.IncompleteCondition(page) is { } incomplete)
        {
            d.Condition("Next", "Disable", incomplete);
            d.Condition("Next", "Enable", $"NOT ({incomplete})");
        }

        return d;
    }

    // A text, heading or link row of a page made of blocks. Text keeps [PROPERTY] references so Windows Installer expands them.
    private static void AddText(DialogSpec d, PageRow row, int index, int y)
    {
        var id = "X_" + index;
        var height = PageLayout.TextHeight(row.Text ?? string.Empty);
        d.Label(id, PageLayout.LabelX, y, 330, height, row.Bold ? "BoldFont" : "DefaultFont", row.Text ?? string.Empty, NoPrefix);
        if (!string.IsNullOrWhiteSpace(row.When))
        {
            d.Condition(id, "Show", row.When);
            d.Condition(id, "Hide", $"NOT ({row.When})");
        }
    }

    private void AddField(DialogSpec d, FieldSpec field, int y, string? when)
    {
        var id = field.Id;
        var controls = new List<string>();
        var labelWidth = PageLayout.LabelWidth;
        if (field.Type != FieldType.Checkbox)
        {
            controls.Add("L_" + id);
            d.Label("L_" + id, PageLayout.LabelX, y + 3, labelWidth, 12, "DefaultFont", PageLayout.EscapeFormatted(field.Label), NoPrefix);
        }

        var x = PageLayout.InputX;
        var w = PageLayout.InputWidth;
        switch (field.Type)
        {
            case FieldType.Checkbox:
                d.Add(new ControlSpec("F_" + id, "CheckBox", PageLayout.LabelX, y, 330, PageLayout.RadioHeight, On, id, PageLayout.EscapeFormatted(field.Label), true));
                d.CheckBoxes.Add((id, "1"));
                controls.Add("F_" + id);
                break;
            case FieldType.Password:
                d.Add(new ControlSpec("F_" + id, "Edit", x, y, w, PageLayout.EditHeight, On | Sunken | PasswordInput, id, null, true));
                controls.Add("F_" + id);
                break;
            case FieldType.Path:
                d.Add(new ControlSpec("F_" + id, "PathEdit", x, y, w - 76, PageLayout.EditHeight, On | Sunken, id, null, true));
                d.Button("B_" + id, x + w - 70, y, 70, PageLayout.EditHeight, S("Browse"));
                d.Event("B_" + id, "[_BrowseProperty]", id, null, 1);
                d.Event("B_" + id, "SpawnDialog", "BrowseDlg", null, 2);
                controls.Add("F_" + id);
                controls.Add("B_" + id);
                break;
            case FieldType.Choice when PageLayout.UsesRadios(field):
                d.Add(new ControlSpec("F_" + id, "RadioButtonGroup", x, y, w, PageLayout.ControlHeight(field), On, id, null, true));
                for (var i = 0; i < field.Options!.Count; i++)
                {
                    d.Radios.Add(new RadioSpec(id, i + 1, field.Options[i], 0, i * PageLayout.RadioHeight, w, PageLayout.RadioHeight,
                        PageLayout.EscapeFormatted(field.Options[i]), w));
                }

                controls.Add("F_" + id);
                break;
            case FieldType.Choice:
                d.Add(new ControlSpec("F_" + id, "ComboBox", x, y, w, PageLayout.EditHeight, On | Sunken | ComboList, id, null, true));
                for (var i = 0; i < field.Options!.Count; i++)
                {
                    d.ComboItems.Add((id, i + 1, field.Options[i], field.Options[i]));
                }

                controls.Add("F_" + id);
                break;
            default: // text, number, port, url, email
                d.Add(new ControlSpec("F_" + id, "Edit", x, y, w, PageLayout.EditHeight, On | Sunken, id, null, true));
                controls.Add("F_" + id);
                break;
        }

        if (!string.IsNullOrWhiteSpace(field.Hint))
        {
            var hintX = field.Type == FieldType.Checkbox ? PageLayout.LabelX + 18 : x;
            d.Label("H_" + id, hintX, y + PageLayout.ControlHeight(field) + 1, 350 - hintX, PageLayout.HintHeight, "DescFont", PageLayout.EscapeFormatted(field.Hint), NoPrefix);
            controls.Add("H_" + id);
        }

        if (!string.IsNullOrWhiteSpace(when))
        {
            foreach (var control in controls)
            {
                d.Condition(control, "Show", when);
                d.Condition(control, "Hide", $"NOT ({when})");
            }
        }
    }
}
