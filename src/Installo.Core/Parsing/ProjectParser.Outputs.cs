using System.Globalization;
using Installo.Core.Build.Permissions;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

public static partial class ProjectParser
{
    // Readers for the outputs section (guide, msix).

    private static OutputsSpec ReadOutputs(ParseContext ctx, YamlMappingNode? node)
    {
        if (node is null)
        {
            return new OutputsSpec();
        }

        var map = new MapReader(ctx, node, "outputs", "intune", "winget", "wingetPackageId", "wingetInstallerUrl", "guide", "sbom", "sbomFormat", "psadt", "answers", "admx", "msix");
        var winget = map.Bool("winget", false);
        var url = map.String("wingetInstallerUrl");
        if (winget && url is null)
        {
            ctx.Warning(ParseCodes.WingetUrlMissing,
                "'outputs.winget' is on but 'outputs.wingetInstallerUrl' is not set. The winget manifest will contain a placeholder URL that you must replace before submitting it.",
                map.Get("winget")!);
        }

        var (guide, guidePdf) = ReadGuide(ctx, map);
        return new OutputsSpec(map.Bool("intune", false), winget, map.String("wingetPackageId"), url, guide)
        {
            GuidePdf = guidePdf,
            Admx = ReadAdmx(ctx, map.Get("admx")),
            Msix = ReadMsix(ctx, map),
            Sbom = map.Bool("sbom", false),
            SbomFormat = map.Enum("sbomFormat", SbomFormat.CycloneDx),
            Psadt = map.Bool("psadt", false),
            Answers = map.Bool("answers", false),
        };
    }

    // 'guide' is true or false, or a mapping { pdf: true } (the Markdown guide stays on).
    private static (bool Guide, bool Pdf) ReadGuide(ParseContext ctx, MapReader outputs)
    {
        if (outputs.Get("guide") is not YamlMappingNode node)
            return (outputs.Bool("guide", true), false);

        var map = new MapReader(ctx, node, "outputs.guide", "pdf");
        return (true, map.Bool("pdf", false));
    }

    // 'msix' is true or false, or a mapping with the package settings.
    private static MsixSpec? ReadMsix(ParseContext ctx, MapReader outputs)
    {
        if (outputs.Get("msix") is not YamlMappingNode node)
            return outputs.Bool("msix", false) ? new MsixSpec() : null;

        var map = new MapReader(ctx, node, "outputs.msix", "identityName", "publisher", "publisherDisplayName", "capabilities", "minVersion");
        var identity = map.String("identityName");
        if (identity is not null && !MsixIdentityName().IsMatch(identity))
            ctx.Error(ParseCodes.InvalidMsixIdentity, $"Invalid 'outputs.msix.identityName' '{identity}'. Use 3 to 50 letters, digits, dots and hyphens, for example Acme.Notes.", map.Get("identityName")!);

        var publisher = map.String("publisher", required: true);
        if (publisher is not null && !MsixPublisher().IsMatch(publisher))
            ctx.Error(ParseCodes.InvalidMsixPublisher, $"Invalid 'outputs.msix.publisher' '{publisher}'. Use the subject of the signing certificate, for example CN=Acme Ltd, O=Acme Ltd, C=US.", map.Get("publisher")!);

        var capabilities = map.StringList("capabilities");
        foreach (var capability in capabilities.Where(c => !MsixCapabilityName().IsMatch(c)))
            ctx.Error(ParseCodes.InvalidMsixCapability, $"Invalid capability '{capability}' in 'outputs.msix.capabilities'. Use a capability name such as runFullTrust or internetClient.", map.Get("capabilities")!);

        var minVersion = map.String("minVersion");
        if (minVersion is not null && !MsixMinVersion().IsMatch(minVersion))
            ctx.Error(ParseCodes.InvalidMsixVersion, $"Invalid 'outputs.msix.minVersion' '{minVersion}'. Use four numbers, for example 10.0.17763.0.", map.Get("minVersion")!);

        return new MsixSpec
        {
            IdentityName = identity,
            Publisher = publisher,
            PublisherDisplayName = map.String("publisherDisplayName"),
            Capabilities = capabilities,
            MinVersion = minVersion,
        };
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^[A-Za-z0-9][-.A-Za-z0-9]{1,48}[A-Za-z0-9]$")]
    private static partial System.Text.RegularExpressions.Regex MsixIdentityName();

    [System.Text.RegularExpressions.GeneratedRegex(@"^\s*[A-Za-z][A-Za-z0-9.]*\s*=\s*\S.*$")]
    private static partial System.Text.RegularExpressions.Regex MsixPublisher();

    [System.Text.RegularExpressions.GeneratedRegex(@"^[A-Za-z][A-Za-z0-9]*$")]
    private static partial System.Text.RegularExpressions.Regex MsixCapabilityName();

    [System.Text.RegularExpressions.GeneratedRegex(@"^\d{1,5}\.\d{1,5}\.\d{1,5}\.\d{1,5}$")]
    private static partial System.Text.RegularExpressions.Regex MsixMinVersion();

}
