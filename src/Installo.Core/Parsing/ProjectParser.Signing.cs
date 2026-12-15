using System.Globalization;
using Installo.Core.Build.Permissions;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

public static partial class ProjectParser
{
    // Reader for the signing section.

    private enum SigningProvider { CertificateStore, PfxFile, AzureArtifactSigning, Command }


    private static SigningSpec? ReadSigning(ParseContext ctx, YamlMappingNode? node)
    {
        if (node is null)
        {
            return null;
        }

        var map = new MapReader(ctx, node, "signing", "provider", "thumbprint", "machineStore", "pfxFile", "pfxPasswordEnv",
            "pfxPassword", "endpoint", "account", "certificateProfile", "command", "timestampUrl", "signFiles");
        var providerText = map.String("provider", required: true);
        if (map.Get("pfxPassword") is { } secret)
        {
            ctx.Error(ParseCodes.LiteralSecret,
                "Do not put the PFX password in the YAML file. Set 'pfxPasswordEnv' to the name of an environment variable that holds it (for example SIGN_PFX_PASSWORD).",
                secret);
        }

        if (providerText is null)
        {
            return null;
        }

        if (!MapReader.Enum<SigningProvider>(providerText, out var provider))
        {
            var valid = string.Join(", ", Enum.GetValues<SigningProvider>().Select(MapReader.Display));
            ctx.Error(ParseCodes.InvalidEnum, $"Invalid value '{providerText}' for 'signing.provider'. Valid values: {valid}.", map.Get("provider")!);
            return null;
        }

        var thumbprint = map.String("thumbprint");
        var pfxFile = map.String("pfxFile");
        var pfxPasswordEnv = map.String("pfxPasswordEnv");
        var endpoint = map.String("endpoint");
        var account = map.String("account");
        var profile = map.String("certificateProfile");
        var command = map.String("command");
        switch (provider)
        {
            case SigningProvider.CertificateStore:
                thumbprint ??= RequiredFor(map, "thumbprint");
                break;
            case SigningProvider.PfxFile:
                pfxFile ??= RequiredFor(map, "pfxFile");
                pfxPasswordEnv ??= RequiredFor(map, "pfxPasswordEnv");
                break;
            case SigningProvider.AzureArtifactSigning:
                endpoint ??= RequiredFor(map, "endpoint");
                account ??= RequiredFor(map, "account");
                profile ??= RequiredFor(map, "certificateProfile");
                break;
            default:
                command ??= RequiredFor(map, "command");
                if (command is not null && !command.Contains("{file}", StringComparison.Ordinal))
                {
                    ctx.Error(ParseCodes.SigningCommandPlaceholder,
                        "'signing.command' must contain the {file} placeholder, which is replaced by the file to sign. Example: mysign.exe {file}",
                        map.Get("command")!);
                }

                break;
        }

        return new SigningSpec(MapReader.Display(provider), thumbprint, map.Bool("machineStore", false), pfxFile, pfxPasswordEnv,
            endpoint, account, profile, command, map.String("timestampUrl"), map.Bool("signFiles", true));
    }

    // Reports a missing required field for the chosen provider; always returns null.
    private static string? RequiredFor(MapReader map, string key)
    {
        map.String(key, required: true);
        return null;
    }

}
