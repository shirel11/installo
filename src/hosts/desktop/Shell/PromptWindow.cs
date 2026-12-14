using System.Windows;
using System.Windows.Controls;

namespace Installo.Studio.Shell;

/// <summary>One field of <see cref="PromptWindow"/>.</summary>
/// <param name="Label">Caption.</param>
/// <param name="Default">Initial value.</param>
/// <param name="Choices">When set, the field is a drop-down with these values.</param>
internal sealed record PromptField(string Label, string Default, IReadOnlyList<string>? Choices = null);

/// <summary>A small modal dialog with a few text or drop-down fields.</summary>
internal sealed class PromptWindow : Window
{
    private readonly List<Control> _inputs = [];

    private PromptWindow(string title, IReadOnlyList<PromptField> fields, string okText)
    {
        Title = title;
        SizeToContent = SizeToContent.Height;
        Width = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        FlowDirection = Loc.IsHebrew ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        var panel = new StackPanel { Margin = new Thickness(20) };
        foreach (PromptField f in fields)
        {
            panel.Children.Add(new TextBlock { Text = f.Label, Margin = new Thickness(0, 0, 0, 4) });
            Control input = f.Choices is null
                ? new TextBox { Text = f.Default }
                : new ComboBox { ItemsSource = f.Choices, SelectedItem = f.Default };
            input.Margin = new Thickness(0, 0, 0, 12);
            _inputs.Add(input);
            panel.Children.Add(input);
        }

        var ok = new Button { Content = okText, IsDefault = true, MinWidth = 88, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = Loc.T("cancel"), IsCancel = true, MinWidth = 88 };
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } });
        Content = panel;
        Loaded += (_, _) => _inputs[0].Focus();
    }

    /// <summary>Shows the dialog. Returns the values, or null when cancelled or a text field is empty.</summary>
    public static IReadOnlyList<string>? Ask(Window owner, string title, IReadOnlyList<PromptField> fields, string okText)
    {
        var w = new PromptWindow(title, fields, okText) { Owner = owner };
        if (w.ShowDialog() != true)
        {
            return null;
        }

        var values = w._inputs.Select(i => i switch
        {
            TextBox t => t.Text.Trim(),
            ComboBox c => c.SelectedItem as string ?? string.Empty,
            _ => string.Empty,
        }).ToList();
        return values.All(v => v.Length > 0) ? values : null;
    }
}
