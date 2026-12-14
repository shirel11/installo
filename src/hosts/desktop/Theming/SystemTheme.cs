using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Installo.Studio.Theming;

/// <summary>Reads the current Windows theme and builds the theme message from it.</summary>
internal static class SystemTheme
{
    /// <summary>Reads the Windows theme (light, dark, high contrast) and the accent color.</summary>
    public static ThemeMessage Read()
    {
        string accent = Hex(SystemParameters.WindowGlassColor);
        if (SystemParameters.HighContrast)
        {
            return ThemeMapper.Build(ThemeKind.HighContrast, accent, new HighContrastColors(
                Hex(SystemColors.WindowColor),
                Hex(SystemColors.WindowTextColor),
                Hex(SystemColors.GrayTextColor),
                Hex(SystemColors.HighlightColor),
                Hex(SystemColors.HighlightTextColor),
                Hex(SystemColors.HotTrackColor),
                Hex(SystemColors.ControlColor)));
        }

        return ThemeMapper.Build(AppsUseDarkTheme() ? ThemeKind.Dark : ThemeKind.Light, accent);
    }

    /// <summary>True when the "app mode" setting of Windows is dark.</summary>
    public static bool AppsUseDarkTheme()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
    }

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
