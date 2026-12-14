using System;
using System.Collections.Generic;
using System.Globalization;
using Installo.VisualStudio.Core;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;

namespace Installo.VisualStudio
{
    /// <summary>Reads the Visual Studio theme: <c>EnvironmentColors</c> and <c>CommonControlsColors</c> through <see cref="VSColorTheme"/>.</summary>
    internal sealed class VsThemeSource : IThemeSource
    {
        // The key strings are those of Core.ThemeMapper.ColorKeys.
        private static readonly Dictionary<string, ThemeResourceKey> Keys = new Dictionary<string, ThemeResourceKey>
        {
            ["EnvironmentColors.ToolWindowBackground"] = EnvironmentColors.ToolWindowBackgroundColorKey,
            ["EnvironmentColors.ToolWindowText"] = EnvironmentColors.ToolWindowTextColorKey,
            ["EnvironmentColors.EnvironmentBackground"] = EnvironmentColors.EnvironmentBackgroundColorKey,
            ["EnvironmentColors.CommandBarMenuBackgroundGradientBegin"] = EnvironmentColors.CommandBarMenuBackgroundGradientBeginColorKey,
            ["EnvironmentColors.ToolWindowBorder"] = EnvironmentColors.ToolWindowBorderColorKey,
            ["CommonControlsColors.ButtonDefault"] = CommonControlsColors.ButtonDefaultColorKey,
            ["CommonControlsColors.ButtonHover"] = CommonControlsColors.ButtonHoverColorKey,
            ["CommonControlsColors.ButtonDefaultText"] = CommonControlsColors.ButtonDefaultTextColorKey,
            ["CommonControlsColors.FocusVisual"] = CommonControlsColors.FocusVisualColorKey,
            ["EnvironmentColors.PanelHyperlink"] = EnvironmentColors.PanelHyperlinkColorKey,
            ["EnvironmentColors.SystemGrayText"] = EnvironmentColors.SystemGrayTextColorKey,
            ["EnvironmentColors.CommandBarHover"] = EnvironmentColors.CommandBarHoverColorKey,
            ["EnvironmentColors.CommandBarSelected"] = EnvironmentColors.CommandBarSelectedColorKey,
            ["EnvironmentColors.CommandBarTextSelected"] = EnvironmentColors.CommandBarTextSelectedColorKey,
            ["CommonControlsColors.TextBoxBackground"] = CommonControlsColors.TextBoxBackgroundColorKey,
            ["CommonControlsColors.TextBoxText"] = CommonControlsColors.TextBoxTextColorKey,
            ["CommonControlsColors.TextBoxBorder"] = CommonControlsColors.TextBoxBorderColorKey,
        };

        public bool IsHighContrast => System.Windows.SystemParameters.HighContrast;

        public string? GetColor(string key)
        {
            if (!Keys.TryGetValue(key, out var resourceKey))
            {
                return null;
            }

            try
            {
                var c = VSColorTheme.GetThemedColor(resourceKey);
                return string.Format(CultureInfo.InvariantCulture, "#{0:x2}{1:x2}{2:x2}", c.R, c.G, c.B);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
            {
                return null;
            }
        }

        public string? GetFontFamily()
        {
            return System.Drawing.SystemFonts.MessageBoxFont?.Name;
        }

        public double GetFontSizePx()
        {
            var f = System.Drawing.SystemFonts.MessageBoxFont;
            return f == null ? 0 : f.SizeInPoints * 96.0 / 72.0;
        }
    }
}

