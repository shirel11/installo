using System.Globalization;
using Installo.Core.Build.Permissions;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Readers for the optional sections: ui, signing, outputs, firewall, urlReservations, scheduledTasks, configEdits, permissions.
public static partial class ProjectParser
{
    private enum SigningProvider { CertificateStore, PfxFile, AzureArtifactSigning, Command }

    private enum FirewallProtocol { Tcp, Udp, Any }

    private enum FirewallDirection { In, Out }

    private enum ConfigValueType { String, Number, Boolean, Null, Raw }

    private static UiSpec ReadUi(ParseContext ctx, YamlMappingNode? node)
    {
        if (node is null)
        {
            return UiSpec.Default;
        }

        var map = new MapReader(ctx, node, "ui", "style", "logo", "launchAfterInstall");
        var style = map.Enum("style", UiStyle.Modern);
        var logo = map.String("logo");
        if (style == UiStyle.None && logo is not null)
        {
            ctx.Warning(ParseCodes.UiLogoIgnored, "'ui.logo' is ignored because 'ui.style' is none.", map.Get("logo")!);
        }

        return new UiSpec(style, logo, map.String("launchAfterInstall"));
    }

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

    private static AdmxSpec? ReadAdmx(ParseContext ctx, YamlNode? node)
    {
        if (node is null)
            return null;
        if (node is not YamlMappingNode mapNode)
        {
            ctx.Error(ParseCodes.WrongType, "'outputs.admx' must be a mapping with a 'policies' list.", node);
            return null;
        }

        var map = new MapReader(ctx, mapNode, "outputs.admx", "policies", "category", "key");
        var key = map.String("key");
        if (key is not null && !IsValidAdmxKey(key))
            ctx.Error(ParseCodes.InvalidAdmxRegistry, $"Invalid registry key '{key}' in 'outputs.admx.key'. Use a path below the hive without a leading backslash, for example Software\\Policies\\Acme\\Notes.", map.Get("key")!);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seq = map.Seq("policies");
        var policies = ReadList(seq, item => ReadAdmxPolicy(ctx, item, seen));
        if (map.Get("policies") is null || seq is { Children.Count: 0 })
            ctx.Error(ParseCodes.InvalidAdmxShape, "'outputs.admx' needs at least one policy in 'policies'.", mapNode);
        return new AdmxSpec(policies) { Category = map.String("category"), Key = key };
    }

    private static AdmxPolicy? ReadAdmxPolicy(ParseContext ctx, YamlNode item, ISet<string> seen)
    {
        if (!AsMap(ctx, item, "outputs.admx.policies", out var node))
            return null;

        var map = new MapReader(ctx, node, "outputs.admx.policies[]", "name", "registry", "key", "value", "type", "displayName",
            "explain", "default", "min", "max", "items");
        var name = map.String("name", required: true);
        if (name is not null)
        {
            if (!IsValidAdmxName(name))
                ctx.Error(ParseCodes.InvalidAdmxName, $"Invalid policy name '{name}'. Use letters, digits and underscores, start with a letter or underscore, and no double underscore.", map.Get("name")!);
            else if (!seen.Add(name))
                ctx.Error(ParseCodes.DuplicateAdmxName, $"Policy name '{name}' is used twice.", map.Get("name")!);
        }

        var scope = AdmxScope.Machine;
        var registry = map.String("registry", required: true);
        if (registry is not null)
        {
            switch (registry.ToLowerInvariant())
            {
                case "hklm": scope = AdmxScope.Machine; break;
                case "hkcu": scope = AdmxScope.User; break;
                case "both": scope = AdmxScope.Both; break;
                default:
                    ctx.Error(ParseCodes.InvalidAdmxRegistry, $"Invalid registry hive '{registry}'. Valid values: HKLM, HKCU, both.", map.Get("registry")!);
                    break;
            }
        }

        var key = map.String("key");
        if (key is not null && !IsValidAdmxKey(key))
            ctx.Error(ParseCodes.InvalidAdmxRegistry, $"Invalid registry key '{key}'. Use a path below the hive without a leading backslash.", map.Get("key")!);
        var valueName = map.String("value", required: true);
        var type = map.Enum("type", AdmxPolicyType.Boolean);
        var displayName = map.String("displayName") ?? name;
        var items = ReadList(map.Seq("items"), i => ReadAdmxItem(ctx, i));
        if (type == AdmxPolicyType.Enum && items.Count == 0)
            ctx.Error(ParseCodes.InvalidAdmxShape, "A policy of type enum needs 'items' (each with 'name' and 'value').", node);
        else if (type != AdmxPolicyType.Enum && map.Get("items") is { } itemsNode)
            ctx.Error(ParseCodes.InvalidAdmxShape, "'items' is only valid for a policy of type enum.", itemsNode);

        long? min = map.Get("min") is null ? null : map.Int("min", 0);
        long? max = map.Get("max") is null ? null : map.Int("max", 0);
        if (min > max)
            ctx.Error(ParseCodes.InvalidAdmxShape, "'min' is larger than 'max'.", node);

        if (name is null || valueName is null || displayName is null)
            return null;
        return new AdmxPolicy(name, scope, valueName, type, displayName)
        {
            Key = key,
            Explain = map.String("explain"),
            Default = map.String("default"),
            Min = min,
            Max = max,
            Items = items,
        };
    }

    private static AdmxEnumItem? ReadAdmxItem(ParseContext ctx, YamlNode item)
    {
        if (!AsMap(ctx, item, "outputs.admx.policies[].items", out var node))
            return null;

        var map = new MapReader(ctx, node, "outputs.admx.policies[].items[]", "name", "value");
        var name = map.String("name", required: true);
        var value = map.String("value", required: true);
        return name is null || value is null ? null : new AdmxEnumItem(name, value);
    }

    private static bool IsValidAdmxName(string name) =>
        name.Length > 0 && (char.IsAsciiLetter(name[0]) || name[0] == '_') && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
        && !name.Contains("__", StringComparison.Ordinal);

    private static bool IsValidAdmxKey(string key) =>
        key.Trim().Length > 0 && !key.StartsWith('\\') && !key.EndsWith('\\') && !key.Contains("\\\\", StringComparison.Ordinal);

    private static FirewallSpec? ReadFirewall(ParseContext ctx, YamlNode item, ISet<string> featureIds)
    {
        if (!AsMap(ctx, item, "firewall", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "firewall[]", "name", "program", "port", "protocol", "direction", "profiles",
            "remoteAddresses", "feature");
        var name = map.String("name", required: true);
        var program = map.String("program");
        var port = map.String("port");
        var protocol = map.Enum("protocol", FirewallProtocol.Tcp);
        var direction = map.Enum("direction", FirewallDirection.In);
        var profiles = ReadProfiles(ctx, map);
        var feature = CheckFeature(ctx, map, featureIds);

        if (program is null && port is null)
        {
            ctx.Error(ParseCodes.FirewallNeedsTarget, "A firewall rule needs a 'program', a 'port', or both.", node);
        }

        if (port is not null)
        {
            if (!IsValidPort(port))
            {
                ctx.Error(ParseCodes.InvalidPort,
                    $"Invalid port '{port}'. Use a number (8080), a range (5000-5010) or a comma list (80,443,8000-8010), with values from 1 to 65535.",
                    map.Get("port")!);
            }
            else if (protocol == FirewallProtocol.Any && map.Get("protocol") is { } protocolNode)
            {
                ctx.Error(ParseCodes.ProtocolAnyWithPort, "A rule with a 'port' must use protocol tcp or udp; windows firewall cannot filter ports for protocol any.", protocolNode);
            }
        }

        return name is null
            ? null
            : new FirewallSpec(name, program, port, MapReader.Display(protocol), MapReader.Display(direction), profiles,
                map.String("remoteAddresses"), feature);
    }

    private static string ReadProfiles(ParseContext ctx, MapReader map)
    {
        var text = map.String("profiles");
        if (text is null)
        {
            return "all";
        }

        var tokens = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.ToLowerInvariant()).Distinct().ToList();
        var ok = tokens.Count > 0 && (tokens is ["all"] || tokens.All(t => t is "domain" or "private" or "public"));
        if (!ok)
        {
            ctx.Error(ParseCodes.InvalidProfiles,
                $"Invalid profiles '{text}'. Use 'all' or a comma list of domain, private, public (for example \"domain,private\").",
                map.Get("profiles")!);
            return "all";
        }

        return string.Join(',', tokens);
    }

    private static bool IsValidPort(string text)
    {
        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        foreach (var part in parts)
        {
            var range = part.Split('-', StringSplitOptions.TrimEntries);
            if (range.Length is < 1 or > 2 || !range.All(IsPortNumber))
            {
                return false;
            }

            if (range.Length == 2 && int.Parse(range[0], CultureInfo.InvariantCulture) > int.Parse(range[1], CultureInfo.InvariantCulture))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsPortNumber(string text) =>
        text.Length is > 0 and <= 5 && text.All(char.IsAsciiDigit)
        && int.Parse(text, CultureInfo.InvariantCulture) is >= 1 and <= 65535;

    private static UrlReservationSpec? ReadUrlReservation(ParseContext ctx, YamlNode item)
    {
        if (!AsMap(ctx, item, "urlReservations", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "urlReservations[]", "url", "account");
        var url = map.String("url", required: true);
        if (url is null)
        {
            return null;
        }

        var scheme = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        if (!scheme || !url.EndsWith('/'))
        {
            ctx.Error(ParseCodes.InvalidUrlReservation,
                $"Invalid URL reservation '{url}'. It must start with http:// or https:// and end with '/', for example http://+:8080/.",
                map.Get("url")!);
        }

        return new UrlReservationSpec(url, map.String("account"));
    }

    private static ScheduledTaskModel? ReadScheduledTask(ParseContext ctx, YamlNode item)
    {
        if (!AsMap(ctx, item, "scheduledTasks", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "scheduledTasks[]", "path", "definition");
        var path = map.String("path", required: true);
        var definition = map.String("definition", required: true);
        return path is null || definition is null ? null : new ScheduledTaskModel(path, definition);
    }

    private static ConfigEditSpec? ReadConfigEdit(ParseContext ctx, YamlNode item)
    {
        if (!AsMap(ctx, item, "configEdits", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "configEdits[]", "file", "format", "path", "value", "type");
        var file = map.String("file", required: true);
        var path = map.String("path", required: true);
        var type = map.Enum("type", ConfigValueType.String);
        var value = map.String("value", allowEmpty: true);
        if (value is null && type != ConfigValueType.Null)
        {
            map.Missing("value");
        }

        ConfigFormat? format = null;
        if (map.Get("format") is not null)
        {
            format = map.Enum("format", ConfigFormat.Json);
        }
        else if (file is not null)
        {
            format = InferFormat(file);
            if (format is null)
            {
                ctx.Error(ParseCodes.ConfigFormatUnknown,
                    $"Cannot infer the format of '{file}' from its extension. Set 'format: json' or 'format: xml' (.json is JSON; .xml and .config are XML).",
                    map.Get("file")!);
            }
        }

        if (format == ConfigFormat.Json && path is not null && !path.StartsWith('/'))
        {
            ctx.Error(ParseCodes.InvalidJsonPointer,
                $"Invalid JSON pointer '{path}'. It must start with '/', for example /Logging/LogLevel/Default.", map.Get("path")!);
        }

        if (format == ConfigFormat.Json && value is not null && !value.Contains('[') && map.Get("value") is { } valueNode)
        {
            ValidateConfigValue(ctx, type, value, valueNode);
        }

        return file is null || path is null || format is null || (value is null && type != ConfigValueType.Null)
            ? null
            : new ConfigEditSpec(file, format.Value, path, value ?? "", MapReader.Display(type));
    }

    private static ConfigFormat? InferFormat(string file) =>
        Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".json" => ConfigFormat.Json,
            ".xml" or ".config" => ConfigFormat.Xml,
            _ => null,
        };

    private static void ValidateConfigValue(ParseContext ctx, ConfigValueType type, string value, YamlNode node)
    {
        var ok = type switch
        {
            ConfigValueType.Number => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _),
            ConfigValueType.Boolean => bool.TryParse(value, out _),
            _ => true,
        };

        if (!ok)
        {
            ctx.Error(ParseCodes.InvalidValue, $"Value '{value}' is not valid for type '{MapReader.Display(type)}'.", node);
        }
    }

    private static PermissionSpec? ReadPermission(ParseContext ctx, YamlNode item)
    {
        if (!AsMap(ctx, item, "permissions", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "permissions[]", "path", "registry", "service", "grant", "sddl");
        var targets = new (PermissionTarget Target, string Key)[]
        {
            (PermissionTarget.Path, "path"), (PermissionTarget.Registry, "registry"), (PermissionTarget.Service, "service"),
        }.Where(t => map.Get(t.Key) is not null).ToList();

        if (targets.Count != 1)
        {
            ctx.Error(ParseCodes.PermissionTargetCount,
                "A permission entry needs exactly one of 'path', 'registry' or 'service'" + (targets.Count == 0 ? "." : $", not {targets.Count}."), node);
        }

        string? name = null;
        var target = PermissionTarget.Path;
        if (targets.Count >= 1)
        {
            target = targets[0].Target;
            name = map.String(targets[0].Key, required: true);
        }

        var ok = targets.Count == 1 && name is not null;
        if (map.Get("sddl") is { } sddlNode)
        {
            var sddl = map.String("sddl");
            if (map.Get("grant") is { } grantNode)
            {
                ctx.Error(ParseCodes.PermissionGrantAndSddl, "'grant' and 'sddl' cannot be used together in one permission entry. Use one or the other.", grantNode);
                return null;
            }

            if (sddl is null)
            {
                return null;
            }

            if (SddlBuilder.ValidateRaw(sddl) is { } problem)
            {
                ctx.Error(ParseCodes.InvalidSddl, $"'permissions[].sddl' is not valid SDDL: {problem}", sddlNode);
                return null;
            }

            return ok ? new PermissionSpec(target, name!, new Dictionary<string, IReadOnlyList<string>>(), sddl.Trim()) : null;
        }

        var grants = ReadGrants(ctx, map, target);
        return !ok || grants is null ? null : new PermissionSpec(target, name!, grants);
    }

    private static Dictionary<string, IReadOnlyList<string>>? ReadGrants(ParseContext ctx, MapReader map, PermissionTarget target)
    {
        var grantNode = map.Map("grant");
        if (grantNode is null)
        {
            if (map.Get("grant") is null)
            {
                ctx.Error(ParseCodes.MissingField, "A permission entry needs 'grant' (account to rights) or 'sddl' (raw SDDL).", map.Node);
            }

            return null;
        }

        if (grantNode.Children.Count == 0)
        {
            ctx.Error(ParseCodes.MissingField, "'permissions[].grant' must list at least one account and right.", grantNode);
            return null;
        }

        var grants = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (k, v) in grantNode.Children)
        {
            if (k is not YamlScalarNode { Value: { Length: > 0 } account })
            {
                ctx.Error(ParseCodes.WrongType, "Each entry in 'grant' must be 'Account: right' or 'Account: [right, right]'.", k);
                continue;
            }

            if (account.Contains('['))
            {
                ctx.Error(ParseCodes.InvalidSddl,
                    $"The grant account '{account}' contains '[': property references are not supported in permission accounts (a property value must never decide who gets access).", k);
                continue;
            }

            var valueNodes = v switch
            {
                YamlScalarNode scalar => [scalar],
                YamlSequenceNode seq => seq.Children.ToList(),
                _ => new List<YamlNode>(),
            };
            if (valueNodes.Count == 0 || valueNodes.Any(n => n is not YamlScalarNode { Value: not null }))
            {
                ctx.Error(ParseCodes.WrongType, $"The rights for '{account}' must be a right name or a non-empty list of right names.", v);
                continue;
            }

            var rights = new List<string>();
            foreach (var n in valueNodes)
            {
                var right = ((YamlScalarNode)n).Value!;
                if (PermissionRights.Canonical(target, right) is not { } canonical)
                {
                    ctx.Error(ParseCodes.InvalidPermissionRight,
                        $"Invalid right '{right}' for {target.ToString().ToLowerInvariant()} permissions. Allowed: {PermissionRights.ValidRights(target)}.", n);
                    continue;
                }

                if (!rights.Contains(canonical))
                {
                    rights.Add(canonical);
                }
            }

            if (rights.Count > 0)
            {
                grants[account] = rights;
            }
        }

        return grants;
    }
}
