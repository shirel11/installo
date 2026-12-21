using System.Text.RegularExpressions;
using Installo.Core.Ids;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// bundle.chain: the packages setup.exe installs in order after the prerequisites (other MSIs, patches, exes, and the main product).
public static partial class ProjectParser
{
    private static List<ChainPackageSpec> ReadChain(ParseContext ctx, YamlSequenceNode? seq)
    {
        var result = new List<ChainPackageSpec>();
        if (seq is null)
        {
            return result;
        }

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in seq.Children)
        {
            ChainPackageSpec? package;
            if (item is YamlScalarNode { Value: ChainPackageSpec.ProductId })
            {
                package = ChainPackageSpec.Product;
            }
            else if (item is YamlMappingNode node)
            {
                package = ReadChainPackage(ctx, node);
            }
            else
            {
                ctx.Error(ParseCodes.InvalidChainPackage,
                    "Each chain item is 'product' (the main MSI) or a package mapping with 'name' and 'source' (or 'url' with 'sha256').", item);
                continue;
            }

            if (package is null)
            {
                continue;
            }

            if (!ids.Add(package.Id))
            {
                ctx.Error(ParseCodes.DuplicateChainPackage,
                    package.IsProduct ? "The chain names 'product' more than once." : $"The chain id '{package.Id}' is used more than once. Give one of them an 'id'.", item);
                continue;
            }

            result.Add(package);
        }

        // The main MSI goes last when the chain does not place it.
        if (result.Count > 0 && !ids.Contains(ChainPackageSpec.ProductId))
        {
            result.Add(ChainPackageSpec.Product);
        }

        return result;
    }

    private static ChainPackageSpec? ReadChainPackage(ParseContext ctx, YamlMappingNode node)
    {
        var map = new MapReader(ctx, node, "bundle.chain[]", "id", "name", "source", "url", "sha256", "type", "arguments", "uninstallArguments",
            "repairArguments", "properties", "successCodes", "rebootCodes", "detect", "when", "vital", "visible");
        var name = map.String("name", required: true);
        var source = map.String("source");
        var url = map.String("url");
        var sha256 = map.String("sha256")?.ToLowerInvariant();
        var type = map.String("type")?.ToLowerInvariant();
        var id = map.String("id") ?? (name is null ? null : Slug(name));
        var ok = name is not null;
        void Error(string message, YamlNode at)
        {
            ctx.Error(ParseCodes.InvalidChainPackage, message, at);
            ok = false;
        }

        if (id is not null && (!Regex.IsMatch(id, "^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$") || string.Equals(id, ChainPackageSpec.ProductId, StringComparison.OrdinalIgnoreCase)))
        {
            Error($"Invalid chain id '{id}'. Use letters, digits, '.', '_' and '-' (not 'product').", map.Get("id") ?? node);
        }

        if ((source is null) == (url is null))
        {
            Error("A chain package needs exactly one of 'source' (a file embedded in setup.exe) or 'url' (with 'sha256').", node);
        }

        if (url is not null && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            Error("'url' must be an https link.", map.Get("url")!);
        }

        if (url is not null && sha256 is null)
        {
            Error("A chain package downloaded from 'url' needs 'sha256' (the SHA-256 of the file).", map.Get("url")!);
        }

        if (sha256 is not null && !Regex.IsMatch(sha256, "^[0-9a-f]{64}$"))
        {
            Error("'sha256' must be 64 hex digits.", map.Get("sha256")!);
        }

        var file = source ?? (url is null ? null : UrlFileName(url));
        if (type is null && file is not null)
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            type = ext is ".msi" or ".msp" or ".exe" ? ext[1..] : null;
            if (type is null)
            {
                Error($"Cannot tell the package type of '{file}'. Use an .msi, .msp or .exe file, or set 'type'.", map.Get("source") ?? map.Get("url")!);
            }
        }
        else if (type is not null and not ("msi" or "msp" or "exe"))
        {
            Error($"Unknown 'type' '{type}'. Use msi, msp or exe.", map.Get("type")!);
        }

        var isMsi = type is "msi" or "msp";
        foreach (var key in isMsi ? new[] { "uninstallArguments", "repairArguments" } : ["properties"])
        {
            if (map.Get(key) is { } n)
            {
                Error(isMsi
                    ? $"'{key}' is for exe packages. An {type} is removed and repaired by its own codes."
                    : "'properties' is for msi and msp packages. Pass exe settings in 'arguments'.", n);
            }
        }

        if (type == "msp" && map.Get("visible") is { } visibleNode)
        {
            Error("'visible' is for msi and exe packages. A patch has no Apps & Features entry of its own.", visibleNode);
        }

        var properties = new List<KeyValuePair<string, string>>();
        if (map.Get("properties") is YamlMappingNode props)
        {
            foreach (var (k, v) in props.Children)
            {
                var key = (k as YamlScalarNode)?.Value;
                if (key is null || !MsiPropertyName.IsValidPublic(key) || v is not YamlScalarNode value)
                {
                    Error("Each chain property is PUBLIC_NAME: value (an upper case MSI property name and a text value).", k);
                    continue;
                }

                properties.Add(new(key, value.Value ?? ""));
            }
        }
        else if (map.Get("properties") is { } badProps && isMsi)
        {
            Error("'properties' must be a mapping of PUBLIC_NAME: value.", badProps);
        }

        var when = ReadChainCondition(ctx, map.Get("when"), ref ok);
        var success = ReadCodes(ctx, map, "successCodes");
        var reboot = ReadCodes(ctx, map, "rebootCodes");
        var (rules, any) = ReadDetect(ctx, map);
        if (!ok)
        {
            return null;
        }

        return new ChainPackageSpec(id!, name!)
        {
            Source = source,
            Url = url,
            Sha256 = sha256,
            Type = type!,
            Arguments = map.String("arguments", allowEmpty: true),
            UninstallArguments = map.String("uninstallArguments", allowEmpty: true),
            RepairArguments = map.String("repairArguments", allowEmpty: true),
            Properties = properties,
            SuccessCodes = success,
            RebootCodes = reboot,
            Detect = rules,
            DetectAny = any,
            When = when,
            Vital = map.Bool("vital", true),
            Visible = map.Bool("visible", false),
        };
    }

    private static ChainCondition? ReadChainCondition(ParseContext ctx, YamlNode? node, ref bool ok)
    {
        if (node is null)
        {
            return null;
        }

        if (node is not YamlMappingNode m)
        {
            ctx.Error(ParseCodes.InvalidChainPackage, "'when' must be a mapping with arch, minOsBuild and/or property.", node);
            ok = false;
            return null;
        }

        var map = new MapReader(ctx, m, "bundle.chain[].when", "arch", "minOsBuild", "property");
        var arch = map.StringList("arch").Select(a => a.Trim().ToLowerInvariant()).ToList();
        if (arch.FirstOrDefault(a => a is not ("x86" or "x64" or "arm64")) is { } bad)
        {
            ctx.Error(ParseCodes.InvalidChainPackage, $"Unknown 'arch' '{bad}'. Use x86, x64 or arm64.", map.Get("arch")!);
            ok = false;
        }

        int? build = map.Get("minOsBuild") is null ? null : map.Int("minOsBuild", 0);
        if (build is < 1)
        {
            ctx.Error(ParseCodes.InvalidChainPackage, "'minOsBuild' is a Windows build number such as 19041.", map.Get("minOsBuild")!);
            ok = false;
        }

        var property = map.String("property");
        if (property is not null && !MsiPropertyName.IsValidPublic(property.Split('=', 2)[0]))
        {
            ctx.Error(ParseCodes.InvalidChainPackage, $"'property' is NAME or NAME=value with an upper case property name given on the setup.exe command line, got '{property}'.", map.Get("property")!);
            ok = false;
        }

        return new ChainCondition(arch, build, property);
    }
}
