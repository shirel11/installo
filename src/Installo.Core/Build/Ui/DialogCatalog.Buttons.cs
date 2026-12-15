using Installo.Core.Model;
using static Installo.Core.Build.Ui.UiAttributes;

namespace Installo.Core.Build.Ui;

// Footer buttons in the classic dialogs (docs/ui-blocks.md, "Buttons"): the standard Back, Next and Cancel buttons honor text,
// hidden and order on the screens whose dialog has that footer; a custom goto button becomes a push button with a NewDialog
// event. Custom open, run and copy buttons have no standard control event and are left out (build info INS3142).
internal sealed partial class DialogCatalog
{
    private static readonly int[] StandardSlots = [BackX, NextX, CancelX];

    private static readonly Dictionary<string, string> ScreenOfDialog = new(StringComparer.Ordinal)
    {
        ["WelcomeDlg"] = "welcome",
        ["LicenseDlg"] = "license",
        ["InstallDirDlg"] = "folder",
        ["CustomizeDlg"] = "features",
        ["VerifyReadyDlg"] = "ready",
        ["VerifyRepairDlg"] = "ready",
        ["VerifyRemoveDlg"] = "ready",
    };

    /// <summary>Most custom buttons that fit left of the Back button.</summary>
    public const int MaxCustomButtons = 2;

    /// <summary>The classic dialog a <c>goto</c> target leads to, or null when the classic wizard has no such dialog.</summary>
    internal static string? TargetDialog(string target, IReadOnlyList<PageSpec> pages, bool license, bool installDir, bool features)
    {
        var page = pages.FirstOrDefault(p => string.Equals(p.Id, target, StringComparison.OrdinalIgnoreCase));
        if (page is not null)
        {
            return PageDialogName(page);
        }

        return target switch
        {
            "welcome" => "WelcomeDlg",
            "license" => license ? "LicenseDlg" : null,
            "folder" => installDir ? "InstallDirDlg" : null,
            "features" => features ? "CustomizeDlg" : null,
            "ready" => "VerifyReadyDlg",
            _ => null,
        };
    }

    /// <summary>The custom buttons of a list that the classic dialogs can show: goto buttons with an existing target, at most <see cref="MaxCustomButtons"/>.</summary>
    internal static (IReadOnlyList<ButtonSpec> Shown, IReadOnlyList<ButtonSpec> Omitted) SplitCustom(
        IEnumerable<ButtonSpec> buttons, Func<string, string?> dialogOf)
    {
        var shown = new List<ButtonSpec>();
        var omitted = new List<ButtonSpec>();
        foreach (var button in buttons.Where(b => b.IsCustom))
        {
            if (button.Action is { Kind: ButtonActionKind.Goto } goTo && dialogOf(goTo.Value) is not null && shown.Count < MaxCustomButtons)
            {
                shown.Add(button);
            }
            else
            {
                omitted.Add(button);
            }
        }

        return (shown, omitted);
    }

    private IReadOnlyList<ButtonSpec>? ButtonsOf(DialogSpec d)
    {
        if (ScreenOfDialog.TryGetValue(d.Name, out var screen))
        {
            return _options.Screens?.FirstOrDefault(s => s.Name == screen)?.Buttons;
        }

        return _customPages.FirstOrDefault(p => PageDialogName(p) == d.Name)?.Buttons;
    }

    // Applies text, hidden and order of the standard buttons, then adds the custom goto buttons. Called at the end of Navigation and
    // for the ready dialogs, after the controls exist. A hidden button keeps its control (its events stay valid) but is not visible.
    private void ApplyButtons(DialogSpec d)
    {
        if (ButtonsOf(d) is not { Count: > 0 } buttons)
        {
            return;
        }

        var standard = buttons.Where(b => !b.IsCustom).ToList();
        var order = ButtonRules.StandardOrder(standard.Select(b => b.Standard!));
        var controls = new Dictionary<string, string[]>
        {
            ["back"] = ["Back"],
            ["next"] = ["Next", "InstallNoShield", "InstallShield"],
            ["cancel"] = ["Cancel"],
        };

        for (var slot = 0; slot < order.Count; slot++)
        {
            var spec = standard.FirstOrDefault(b => b.Standard == order[slot]);
            foreach (var id in controls[order[slot]])
            {
                var at = d.Controls.FindIndex(c => c.Id == id);
                if (at < 0)
                {
                    continue;
                }

                var control = d.Controls[at] with { X = StandardSlots[slot] };
                if (spec?.Text is { Length: > 0 } text)
                {
                    control = control with { Text = PageLayout.EscapeFormatted(text) };
                }

                if (spec?.Hidden == true)
                {
                    control = control with { Attributes = control.Attributes & ~Visible };
                }

                d.Controls[at] = control;
            }
        }

        var (shown, _) = SplitCustom(buttons, target => TargetDialog(target, _customPages, _license, _installDir, _features));
        var x = 20;
        for (var i = 0; i < shown.Count; i++)
        {
            var button = shown[i];
            var id = "Custom_" + button.Id;
            d.Button(id, x, ButtonY, ButtonWidth, ButtonHeight, PageLayout.EscapeFormatted(button.Text ?? string.Empty));
            d.Event(id, "NewDialog", TargetDialog(button.Action!.Value, _customPages, _license, _installDir, _features)!);
            if (!string.IsNullOrWhiteSpace(button.When))
            {
                d.Condition(id, "Show", button.When);
                d.Condition(id, "Hide", $"NOT ({button.When})");
            }

            x += ButtonWidth + 8;
        }
    }
}
