using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace Installo.Studio.Shell;

/// <summary>A window that shows a read-only text report or a PNG image (Diff and Preview results).</summary>
internal static class ResultWindow
{
    /// <summary>Shows monospaced text.</summary>
    public static void ShowText(Window owner, string title, string text)
    {
        var box = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"),
            TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(12),
            FlowDirection = FlowDirection.LeftToRight,
        };
        Show(owner, title, box, 900, 640);
    }

    /// <summary>Shows a PNG.</summary>
    public static void ShowPng(Window owner, string title, byte[] png)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = new MemoryStream(png);
        bitmap.EndInit();
        bitmap.Freeze();
        var image = new Image { Source = bitmap, Stretch = System.Windows.Media.Stretch.None, Margin = new Thickness(16) };
        Show(owner, title, new ScrollViewer { Content = image, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, Math.Min(bitmap.PixelWidth + 64, 1200), Math.Min(bitmap.PixelHeight + 96, 900));
    }

    private static void Show(Window owner, string title, UIElement content, double width, double height)
    {
        new Window
        {
            Owner = owner,
            Title = title,
            Width = width,
            Height = height,
            Content = content,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            FlowDirection = owner.FlowDirection,
        }.Show();
    }
}
