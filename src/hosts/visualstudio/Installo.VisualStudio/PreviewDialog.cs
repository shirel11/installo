using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualStudio.PlatformUI;

namespace Installo.VisualStudio
{
    /// <summary>The choice made in <see cref="PreviewDialog"/>.</summary>
    internal sealed class PreviewChoice
    {
        public string Page { get; set; } = "welcome";

        public string Language { get; set; } = "en";

        public bool Dark { get; set; }
    }

    /// <summary>A small themed dialog that asks which installer page to render.</summary>
    internal sealed class PreviewDialog : DialogWindow
    {
        private static readonly string[] Pages = { "welcome", "license", "folder", "ready", "maint", "progress", "ok", "fail", "cancel" };

        private readonly ComboBox _page = new ComboBox { ItemsSource = Pages, SelectedIndex = 0, Margin = new Thickness(0, 0, 0, 8) };
        private readonly ComboBox _lang = new ComboBox { ItemsSource = new[] { "en", "he" }, SelectedIndex = 0, Margin = new Thickness(0, 0, 0, 8) };
        private readonly CheckBox _dark = new CheckBox { Content = "Dark", Margin = new Thickness(0, 0, 0, 12) };

        private PreviewDialog()
        {
            Title = "Preview installer page";
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var ok = new Button { Content = "Preview", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
            ok.Click += (s, e) => DialogResult = true;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            var panel = new StackPanel { Margin = new Thickness(16), MinWidth = 260 };
            panel.Children.Add(new TextBlock { Text = "Page", Margin = new Thickness(0, 0, 0, 4) });
            panel.Children.Add(_page);
            panel.Children.Add(new TextBlock { Text = "Language", Margin = new Thickness(0, 0, 0, 4) });
            panel.Children.Add(_lang);
            panel.Children.Add(_dark);
            panel.Children.Add(buttons);
            Content = panel;
        }

        /// <summary>Shows the dialog. Returns null when cancelled.</summary>
        public static PreviewChoice? Ask()
        {
            var d = new PreviewDialog();
            return d.ShowModal() == true
                ? new PreviewChoice { Page = (string)d._page.SelectedItem, Language = (string)d._lang.SelectedItem, Dark = d._dark.IsChecked == true }
                : null;
        }
    }
}
