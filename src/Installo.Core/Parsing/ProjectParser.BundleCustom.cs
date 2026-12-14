using System.Globalization;
using System.Text.RegularExpressions;
using Installo.Core.Bundle;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Custom (user defined) and driver prerequisites, and their detection rules.
public static partial class ProjectParser
{
    private static readonly Regex VersionPattern = new(@"^\d+(\.\d+){0,3}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static PrerequisiteSpec? ReadCustomPrerequisite(ParseContext ctx, YamlMappingNode node)
    {
        var map = new MapReader(ctx, node, "prerequisites[]", "name", "source", "url", "sha256", "type", "driver", "arguments", "successCodes", "rebootCodes",
            "detect", "optional", "requiresAdmin", "verifyAfterReboot");
        var name = map.String("name", required: true);
        var source = map.String("source");
        var url = map.String("url");
        var sha256 = map.String("sha256")?.ToLowerInvariant();
        var type = map.String("type")?.ToLowerInvariant();
        var driver = map.String("driver");
        var ok = name is not null;

        var kinds = new[] { source, url, driver }.Count(v => v is not null);
        if (kinds != 1)
        {
            ctx.Error(ParseCodes.InvalidCustomPrerequisite,
                $"A custom prerequisite needs exactly one of 'source' (embedded file), 'url' (with 'sha256') or 'driver' (.inf), but has {kinds}.", node);
            ok = false;
        }

        if (sha256 is not null && !Regex.IsMatch(sha256, "^[0-9a-f]{64}$"))
        {
            ctx.Error(ParseCodes.InvalidCustomPrerequisite, "'sha256' must be 64 hex digits.", map.Get("sha256")!);
            ok = false;
        }

        if (url is not null && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Error(ParseCodes.InvalidCustomPrerequisite, "'url' must be an https link.", map.Get("url")!);
            ok = false;
        }

        if (type is not null && type is not ("exe" or "msi" or "msu"))
        {
            ctx.Error(ParseCodes.InvalidCustomPrerequisite, $"Unknown 'type' '{type}'. Use exe, msi or msu.", map.Get("type")!);
            ok = false;
        }

        if (driver is not null && !driver.EndsWith(".inf", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Error(ParseCodes.InvalidCustomPrerequisite, "'driver' must be the path of an .inf file.", map.Get("driver")!);
            ok = false;
        }

        var file = source ?? (url is null ? null : UrlFileName(url));
        if (driver is null && file is not null)
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (type is null && ext is ".exe" or ".msi" or ".msu")
            {
                type = ext[1..];
            }
            else if (type is null && source is not null)
            {
                ctx.Error(ParseCodes.InvalidCustomPrerequisite, $"'source' must be an .exe, .msi or .msu file (or set 'type'), got '{file}'.", map.Get("source")!);
                ok = false;
            }
        }

        var success = ReadCodes(ctx, map, "successCodes");
        var reboot = ReadCodes(ctx, map, "rebootCodes");
        var (rules, any) = ReadDetect(ctx, map);
        if (!ok)
        {
            return null;
        }

        return new PrerequisiteSpec("custom-" + Slug(name!), map.Bool("optional", false))
        {
            Name = name,
            Source = source,
            Url = url,
            Sha256 = sha256,
            Type = driver is null ? type ?? "exe" : null,
            Driver = driver,
            Arguments = map.String("arguments"),
            SuccessCodes = success,
            RebootCodes = reboot,
            Detect = rules,
            DetectAny = any,
            RequiresAdmin = map.Bool("requiresAdmin", true),
            VerifyAfterReboot = map.Bool("verifyAfterReboot", false),
        };
    }

    private static string UrlFileName(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? Path.GetFileName(uri.AbsolutePath) : "";

    private static string Slug(string name)
    {
        var slug = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        return slug.Length == 0 ? "item" : slug;
    }

    private static List<long> ReadCodes(ParseContext ctx, MapReader map, string key)
    {
        var codes = new List<long>();
        foreach (var text in map.StringList(key))
        {
            var t = text.Trim();
            var parsed = t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? long.TryParse(t[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var h) ? (long?)h : null
                : long.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) ? d : null;
            if (parsed is null)
            {
                ctx.Error(ParseCodes.InvalidCustomPrerequisite, $"'{key}' must hold exit codes (numbers, or 0x hex), got '{text}'.", map.Get(key)!);
            }
            else
            {
                codes.Add(parsed.Value);
            }
        }

        return codes;
    }

    // detect: a list (all rules must pass) or a mapping { all: [...] } / { any: [...] }.
    private static (List<DetectionRule> Rules, bool Any) ReadDetect(ParseContext ctx, MapReader map)
    {
        var rules = new List<DetectionRule>();
        var node = map.Get("detect");
        var any = false;
        YamlSequenceNode? seq = node as YamlSequenceNode;
        if (node is YamlMappingNode group)
        {
            var g = new MapReader(ctx, group, "prerequisites[].detect", "all", "any");
            if (g.Get("all") is not null && g.Get("any") is not null)
            {
                ctx.Error(ParseCodes.InvalidDetectRule, "Use either 'all' or 'any' under 'detect', not both.", group);
            }

            any = g.Get("any") is not null;
            seq = g.Seq(any ? "any" : "all");
        }
        else if (node is not null and not YamlSequenceNode)
        {
            ctx.Error(ParseCodes.InvalidDetectRule, "'detect' must be a list of rules (registry, file, msiProduct, service, driver).", node);
        }

        if (seq is null)
        {
            return (rules, any);
        }

        foreach (var item in seq.Children)
        {
            if (ReadRule(ctx, item) is { } rule)
            {
                rules.Add(rule);
            }
        }

        if (seq.Children.Count == 0)
        {
            ctx.Error(ParseCodes.InvalidDetectRule, "'detect' needs at least one rule.", seq);
        }

        return (rules, any);
    }

    private static DetectionRule? ReadRule(ParseContext ctx, YamlNode item)
    {
        if (item is not YamlMappingNode node || node.Children.Count != 1 || node.Children.First().Key is not YamlScalarNode kind
            || node.Children.First().Value is not YamlMappingNode body)
        {
            ctx.Error(ParseCodes.InvalidDetectRule,
                "Each detect rule is a single-key mapping such as 'registry: { key: ..., value: ... }'. Kinds: registry, file, msiProduct, service, driver.", item);
            return null;
        }

        var path = "prerequisites[].detect[]." + kind.Value;
        string? Version(MapReader m)
        {
            var v = m.String("minVersion");
            if (v is not null && !VersionPattern.IsMatch(v))
            {
                ctx.Error(ParseCodes.InvalidDetectRule, $"'minVersion' must look like 3.2 or 3.2.0.0, got '{v}'.", m.Get("minVersion")!);
                return null;
            }

            return v;
        }

        switch (kind.Value)
        {
            case "registry":
            {
                var m = new MapReader(ctx, body, path, "key", "value", "equals", "minVersion", "view");
                var key = m.String("key", required: true);
                var view = m.String("view");
                var equals = m.String("equals", allowEmpty: true);
                var min = Version(m);
                if (key is null)
                {
                    return null;
                }

                string? hive = null;
                var rest = key;
                foreach (var (prefix, h) in new[] { ("HKLM\\", "HKLM"), ("HKEY_LOCAL_MACHINE\\", "HKLM"), ("HKCU\\", "HKCU"), ("HKEY_CURRENT_USER\\", "HKCU") })
                {
                    if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        hive = h;
                        rest = key[prefix.Length..];
                        break;
                    }
                }

                if (hive is null)
                {
                    ctx.Error(ParseCodes.InvalidDetectRule, "A registry 'key' must start with HKLM\\ or HKCU\\ (for example HKLM\\SOFTWARE\\Contoso).", m.Get("key")!);
                    return null;
                }

                if (view is not null and not ("32" or "64"))
                {
                    ctx.Error(ParseCodes.InvalidDetectRule, "'view' must be 32 or 64.", m.Get("view")!);
                    return null;
                }

                var value = m.String("value") ?? "";
                if ((min is not null || equals is not null) && value.Length == 0)
                {
                    ctx.Error(ParseCodes.InvalidDetectRule, "'minVersion' and 'equals' need a 'value' name to compare.", body);
                    return null;
                }

                if (min is not null && equals is not null)
                {
                    ctx.Error(ParseCodes.InvalidDetectRule, "Use either 'minVersion' or 'equals', not both.", body);
                    return null;
                }

                var op = min is not null ? "versionAtLeast" : equals is not null ? "stringEquals" : "exists";
                return new DetectionRule("registryValue", Hive: hive, View: view ?? "default", Key: rest, Value: value, Op: op, Data: min ?? equals);
            }
            case "file":
            {
                var m = new MapReader(ctx, body, path, "path", "minVersion");
                var file = m.String("path", required: true);
                var min = Version(m);
                return file is null ? null : new DetectionRule("file", Path: file, MinVersion: min);
            }
            case "msiProduct":
            {
                var m = new MapReader(ctx, body, path, "productCode", "upgradeCode", "minVersion");
                var product = ReadGuidText(ctx, m, "productCode");
                var upgrade = ReadGuidText(ctx, m, "upgradeCode");
                var min = Version(m);
                if ((product is null) == (upgrade is null))
                {
                    ctx.Error(ParseCodes.InvalidDetectRule, "An msiProduct rule needs exactly one of 'productCode' or 'upgradeCode' (a GUID).", body);
                    return null;
                }

                return new DetectionRule("msiProduct", ProductCode: product, UpgradeCode: upgrade, MinVersion: min);
            }
            case "service":
            {
                var m = new MapReader(ctx, body, path, "name", "state");
                var service = m.String("name", required: true);
                var state = m.String("state")?.ToLowerInvariant() ?? "exists";
                if (state is not ("exists" or "running"))
                {
                    ctx.Error(ParseCodes.InvalidDetectRule, "A service 'state' must be exists or running.", m.Get("state")!);
                    return null;
                }

                return service is null ? null : new DetectionRule("service", ServiceName: service, State: state);
            }
            case "driver":
            {
                var m = new MapReader(ctx, body, path, "inf", "minVersion");
                var inf = m.String("inf", required: true);
                var min = Version(m);
                if (inf is not null && (!inf.EndsWith(".inf", StringComparison.OrdinalIgnoreCase) || inf.IndexOfAny(['\\', '/']) >= 0))
                {
                    ctx.Error(ParseCodes.InvalidDetectRule, "A driver rule 'inf' is the original .inf file name (for example contoso.inf), without a folder.", m.Get("inf")!);
                    return null;
                }

                return inf is null ? null : new DetectionRule("driver", Inf: inf, MinVersion: min);
            }
            default:
                ctx.Error(ParseCodes.InvalidDetectRule, $"Unknown detect rule '{kind.Value}'. Kinds: registry, file, msiProduct, service, driver.", kind);
                return null;
        }
    }

    private static string? ReadGuidText(ParseContext ctx, MapReader m, string key)
    {
        var text = m.String(key);
        if (text is null)
        {
            return null;
        }

        if (!Guid.TryParse(text, out var guid))
        {
            ctx.Error(ParseCodes.InvalidDetectRule, $"'{key}' must be a GUID, got '{text}'.", m.Get(key)!);
            return null;
        }

        return guid.ToString("B").ToUpperInvariant();
    }
}
