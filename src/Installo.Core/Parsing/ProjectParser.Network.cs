using System.Globalization;
using Installo.Core.Build.CustomActions;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

public static partial class ProjectParser
{
    // Readers for firewall and urlReservations.


    private static FirewallSpec? ReadFirewall(ParseContext ctx, YamlNode item, ISet<string> featureIds)
    {
        if (!AsMap(ctx, item, "firewall", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "firewall[]", "name", "program", "port", "protocol", "direction", "profiles",
            "remoteAddresses", "feature", "action", "icmpTypes", "service", "localAddresses", "interfaceTypes", "edgeTraversal");
        var name = map.String("name", required: true);
        var program = map.String("program");
        var port = map.String("port");
        var protocol = map.Enum("protocol", FirewallProtocol.Tcp);
        var direction = map.Enum("direction", FirewallDirection.In);
        var action = map.Enum("action", FirewallAction.Allow);
        var profiles = ReadProfiles(ctx, map);
        var feature = CheckFeature(ctx, map, featureIds);
        var service = map.String("service");
        var remote = map.String("remoteAddresses");
        var icmpTypes = map.String("icmpTypes");
        var icmp = protocol is FirewallProtocol.IcmpV4 or FirewallProtocol.IcmpV6;
        var interfaceTypes = ReadInterfaceTypes(ctx, map);
        var edge = map.Bool("edgeTraversal", false);

        if (program is null && port is null && service is null && !icmp && remote is null)
        {
            ctx.Error(ParseCodes.FirewallNeedsTarget, "A firewall rule needs a 'program', a 'port', a 'service', an ICMP protocol or 'remoteAddresses'.", node);
        }

        if (port is not null)
        {
            if (!IsValidPort(port))
            {
                ctx.Error(ParseCodes.InvalidPort,
                    $"Invalid port '{port}'. Use a number (8080), a range (5000-5010) or a comma list (80,443,8000-8010), with values from 1 to 65535.",
                    map.Get("port")!);
            }
            else if (protocol is not (FirewallProtocol.Tcp or FirewallProtocol.Udp) && map.Get("protocol") is { } protocolNode)
            {
                ctx.Error(ParseCodes.ProtocolAnyWithPort, "A rule with a 'port' must use protocol tcp or udp; windows firewall cannot filter ports for other protocols.", protocolNode);
            }
        }

        if (icmpTypes is not null)
        {
            if (!icmp)
            {
                ctx.Error(ParseCodes.FirewallIcmpTypes, "'icmpTypes' needs protocol icmpv4 or icmpv6.", map.Get("icmpTypes")!);
            }
            else if (!IsValidIcmpTypes(icmpTypes))
            {
                ctx.Error(ParseCodes.FirewallIcmpTypes,
                    $"Invalid icmpTypes '{icmpTypes}'. Use type:code pairs separated by commas, for example \"8:*\" or \"3:4,11:*\" (type 0-255, code 0-255 or *).",
                    map.Get("icmpTypes")!);
            }
        }

        if (edge && (direction != FirewallDirection.In || action != FirewallAction.Allow))
        {
            ctx.Error(ParseCodes.FirewallEdgeTraversal, "'edgeTraversal' is only allowed on inbound allow rules.", map.Get("edgeTraversal")!);
        }

        return name is null
            ? null
            : ctx.At(new FirewallSpec(name, program, port, MapReader.Display(protocol).ToLowerInvariant(), MapReader.Display(direction), profiles,
                remote, feature, MapReader.Display(action), icmpTypes?.Replace(" ", "", StringComparison.Ordinal), service, map.String("localAddresses"),
                interfaceTypes, edge), item);
    }

    /// <summary>ICMP type:code list such as <c>8:*</c> or <c>3:4,11:*</c> (type 0-255, code 0-255 or <c>*</c>).</summary>
    internal static bool IsValidIcmpTypes(string text)
    {
        foreach (var part in text.Replace(" ", "", StringComparison.Ordinal).Split(','))
        {
            var pair = part.Split(':');
            if (pair.Length != 2 || !IsByte(pair[0]) || !(pair[1] == "*" || IsByte(pair[1])))
            {
                return false;
            }
        }

        return true;

        static bool IsByte(string t) => t.Length is > 0 and <= 3 && t.All(char.IsAsciiDigit) && int.Parse(t, CultureInfo.InvariantCulture) <= 255;
    }

    private static string ReadInterfaceTypes(ParseContext ctx, MapReader map)
    {
        var text = map.String("interfaceTypes");
        if (text is null)
        {
            return "all";
        }

        var tokens = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        string? Canonical(string t) => t.ToLowerInvariant() switch { "all" => "all", "lan" => "lan", "wireless" => "wireless", "remoteaccess" => "remoteAccess", _ => null };
        var mapped = tokens.Select(Canonical).ToList();
        if (mapped.Count == 0 || mapped.Any(m => m is null) || (mapped.Contains("all") && mapped.Count > 1))
        {
            ctx.Error(ParseCodes.FirewallInterfaceTypes,
                $"Invalid interfaceTypes '{text}'. Use 'all' or a comma list of lan, wireless, remoteAccess.", map.Get("interfaceTypes")!);
            return "all";
        }

        return string.Join(',', mapped);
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

}
