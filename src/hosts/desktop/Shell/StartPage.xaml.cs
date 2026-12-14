using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Installo.Studio.Shell;

/// <summary>The start screen of the standalone app (STUDIO.md 7.1): three cards and the recent projects with a status light each.</summary>
public partial class StartPage : UserControl
{
    private static readonly Brush Ok = Freeze(new SolidColorBrush(Color.FromRgb(0x10, 0x7C, 0x10)));
    private static readonly Brush Missing = Freeze(new SolidColorBrush(Color.FromRgb(0xC5, 0x0F, 0x1F)));

    /// <summary>Creates the page.</summary>
    public StartPage()
    {
        InitializeComponent();
        Title.Text = Loc.T("startTitle");
        Subtitle.Text = Loc.T("startSubtitle");
        NewTitle.Text = Loc.T("cardNew");
        NewHint.Text = Loc.T("cardNewHint");
        OpenTitle.Text = Loc.T("cardOpen");
        OpenHint.Text = Loc.T("cardOpenHint");
        ImportTitle.Text = Loc.T("cardImport");
        ImportHint.Text = Loc.T("cardImportHint");
        RecentTitle.Text = Loc.T("recent");
        DropHint.Text = Loc.T("dropHint");
    }

    /// <summary>Raised when the user chooses "new project".</summary>
    internal event Action? NewRequested;

    /// <summary>Raised when the user chooses "open".</summary>
    internal event Action? OpenRequested;

    /// <summary>Raised when the user picks a recent project.</summary>
    internal event Action<string>? RecentRequested;

    /// <summary>Shows the recent projects.</summary>
    internal void SetRecent(IEnumerable<string> paths)
    {
        var items = paths.Select(p =>
        {
            bool exists = File.Exists(p);
            return new RecentItem(p, Path.GetFileName(p), Path.GetDirectoryName(p) ?? string.Empty,
                exists ? Ok : Missing, Loc.T(exists ? "recentOk" : "recentMissing"));
        }).ToList();
        RecentList.ItemsSource = items;
        RecentTitle.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static Brush Freeze(Brush b)
    {
        b.Freeze();
        return b;
    }

    private void OnNew(object sender, RoutedEventArgs e) => NewRequested?.Invoke();

    private void OnOpen(object sender, RoutedEventArgs e) => OpenRequested?.Invoke();

    private void OnRecentClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string path })
        {
            RecentRequested?.Invoke(path);
        }
    }

    /// <summary>One row of the recent list.</summary>
    private sealed record RecentItem(string Path, string Name, string Folder, Brush Light, string LightTip);
}
