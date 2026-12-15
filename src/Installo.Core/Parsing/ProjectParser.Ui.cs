using System.Globalization;
using Installo.Core.Build.Permissions;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

public static partial class ProjectParser
{
    // Reader for the ui section.

    private static UiSpec ReadUi(ParseContext ctx, YamlMappingNode? node, ISet<string> fieldIds)
    {
        if (node is null)
        {
            return UiSpec.Default;
        }

        var map = new MapReader(ctx, node, "ui", "style", "logo", "launchAfterInstall", "screens", "languages", "strings", "accent");
        var style = map.Enum("style", UiStyle.Modern);
        var logo = map.String("logo");
        if (style == UiStyle.None && logo is not null)
        {
            ctx.Warning(ParseCodes.UiLogoIgnored, "'ui.logo' is ignored because 'ui.style' is none.", map.Get("logo")!);
        }

        var accent = map.String("accent");
        if (accent is not null && !System.Text.RegularExpressions.Regex.IsMatch(accent, "^#[0-9A-Fa-f]{6}$"))
        {
            ctx.Error(ParseCodes.InvalidUiAccent,
                $"Invalid 'ui.accent' '{accent}'. Use a color as #RRGGBB, for example #0067C0.", map.Get("accent")!);
            accent = null;
        }

        return ctx.At(new UiSpec(style, logo, map.String("launchAfterInstall"), ReadScreens(ctx, map.Map("screens"), fieldIds))
        {
            Accent = accent,
            Languages = ReadUiLanguages(ctx, map),
            Strings = ReadUiStrings(ctx, map),
        }, map.Get("launchAfterInstall") ?? node);
    }

}
