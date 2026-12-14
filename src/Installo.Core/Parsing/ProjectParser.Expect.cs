using System.Text.RegularExpressions;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for the expect section: assertions that installo test evaluates inside the Windows Sandbox.
public static partial class ProjectParser
{
    private static readonly (ExpectKind Kind, string Key)[] ExpectKinds =
    [
        (ExpectKind.File, "file"),
        (ExpectKind.Registry, "registry"),
        (ExpectKind.Service, "service"),
        (ExpectKind.Run, "run"),
        (ExpectKind.Http, "http"),
        (ExpectKind.Port, "port"),
        (ExpectKind.Shortcut, "shortcut"),
        (ExpectKind.Environment, "environment"),
    ];

    private static readonly string[] ExpectHives = ["HKLM", "HKCU", "HKCR", "HKU"];
    private static readonly string[] ExpectLocalHosts = ["localhost", "127.0.0.1", "[::1]"];
    private static readonly Regex ExpectVersionPattern = new(@"^\d{1,5}(\.\d{1,5}){1,3}$", RegexOptions.CultureInvariant);

    private static List<ExpectSpec> ReadExpect(ParseContext ctx, YamlSequenceNode? seq) =>
        ReadList(seq, item => ReadExpectEntry(ctx, item));

    private static string[] ExpectKeysFor(ExpectKind kind) => kind switch
    {
        ExpectKind.File => ["file", "minVersion", "after", "afterUninstall"],
        ExpectKind.Registry => ["registry", "name", "equals", "after", "afterUninstall"],
        ExpectKind.Service => ["service", "status", "start", "timeoutSeconds", "after", "afterUninstall"],
        ExpectKind.Run => ["run", "arguments", "exitCode", "outputContains", "timeoutSeconds", "after"],
        ExpectKind.Http => ["http", "status", "timeoutSeconds", "after"],
        ExpectKind.Port => ["port", "timeoutSeconds", "after", "afterUninstall"],
        ExpectKind.Shortcut => ["shortcut", "location", "target", "after", "afterUninstall"],
        _ => ["environment", "contains", "after", "afterUninstall"],
    };

    private static ExpectSpec? ReadExpectEntry(ParseContext ctx, YamlNode item)
    {
        if (!AsMap(ctx, item, "expect", out var node))
        {
            return null;
        }

        var present = ExpectKinds.Where(k => node.Children.Keys.OfType<YamlScalarNode>().Any(s => s.Value == k.Key)).ToList();
        var allKinds = ExpectKinds.Select(k => k.Key).ToArray();
        if (present.Count != 1)
        {
            var first = node.Children.Keys.OfType<YamlScalarNode>().FirstOrDefault(s => s.Value is not null);
            var hint = present.Count == 0 && first?.Value is { } text ? EditDistance.Closest(text, allKinds) : null;
            ctx.Error(ParseCodes.ExpectKindCount,
                $"An expect entry needs exactly one of {string.Join(", ", allKinds.Select(k => $"'{k}'"))}"
                + (present.Count == 0 ? "." : $", not {present.Count}.")
                + (hint is null ? "" : $" Did you mean '{hint}'?"),
                first ?? (YamlNode)node);
            return null;
        }

        var (kind, key) = present[0];
        var map = new MapReader(ctx, node, "expect[]", ExpectKeysFor(kind));
        var target = kind == ExpectKind.Port ? ReadExpectPort(ctx, map, key) : map.String(key, required: true);
        if (target is null)
        {
            return null;
        }

        var spec = new ExpectSpec(kind, target)
        {
            After = ReadExpectPhases(ctx, map),
            AfterUninstall = kind is ExpectKind.Run or ExpectKind.Http
                ? ExpectAfterUninstall.Ignore
                : map.Enum("afterUninstall", ExpectAfterUninstall.Absent),
        };

        if (kind is ExpectKind.Service or ExpectKind.Run or ExpectKind.Http or ExpectKind.Port)
        {
            spec = spec with { TimeoutSeconds = ReadExpectTimeout(ctx, map) };
        }

        return kind switch
        {
            ExpectKind.File => ReadExpectFile(ctx, map, spec),
            ExpectKind.Registry => ReadExpectRegistry(ctx, map, spec),
            ExpectKind.Service => spec with
            {
                ServiceStatus = map.Get("status") is null ? null : map.Enum("status", ExpectServiceStatus.Running),
                StartType = map.Get("start") is null ? null : map.Enum("start", ServiceStart.Auto),
            },
            ExpectKind.Run => ReadExpectRun(ctx, map, spec),
            ExpectKind.Http => ReadExpectHttp(ctx, map, spec),
            ExpectKind.Shortcut => spec with
            {
                Location = map.Get("location") is null ? null : map.Enum("location", ShortcutLocation.StartMenu),
                ShortcutTarget = map.String("target"),
            },
            ExpectKind.Environment => spec with { Contains = map.String("contains") },
            _ => spec,
        };
    }

    private static string? ReadExpectPort(ParseContext ctx, MapReader map, string key)
    {
        var port = map.Int(key, -1);
        if (port == -1)
        {
            return null;
        }

        if (port is < 1 or > 65535)
        {
            ctx.Error(ParseCodes.ExpectNumberOutOfRange, $"'expect[].port' must be between 1 and 65535, not {port}.", map.Get(key)!);
            return null;
        }

        return port.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static int ReadExpectTimeout(ParseContext ctx, MapReader map)
    {
        var seconds = map.Int("timeoutSeconds", ExpectSpec.DefaultTimeoutSeconds);
        if (seconds is < 1 or > 600)
        {
            ctx.Error(ParseCodes.ExpectNumberOutOfRange, $"'expect[].timeoutSeconds' must be between 1 and 600, not {seconds}.", map.Get("timeoutSeconds")!);
            return ExpectSpec.DefaultTimeoutSeconds;
        }

        return seconds;
    }

    private static IReadOnlyList<ExpectPhase> ReadExpectPhases(ParseContext ctx, MapReader map)
    {
        if (map.Get("after") is not { } node)
        {
            return [ExpectPhase.Install];
        }

        var phases = new List<ExpectPhase>();
        var valid = string.Join(", ", Enum.GetValues<ExpectPhase>().Select(MapReader.Display));
        foreach (var text in map.StringList("after"))
        {
            if (!MapReader.Enum<ExpectPhase>(text, out var phase))
            {
                ctx.Error(ParseCodes.InvalidExpectPhase, $"Invalid step '{text}' in 'expect[].after'. Valid steps: {valid}.", node);
            }
            else if (!phases.Contains(phase))
            {
                phases.Add(phase);
            }
        }

        return phases.Count == 0 ? [ExpectPhase.Install] : phases;
    }

    private static ExpectSpec ReadExpectFile(ParseContext ctx, MapReader map, ExpectSpec spec)
    {
        var version = map.String("minVersion");
        if (version is not null && !ExpectVersionPattern.IsMatch(version))
        {
            ctx.Error(ParseCodes.InvalidExpectVersion,
                $"Invalid 'expect[].minVersion' '{version}'. Use two to four numeric fields, for example 1.4.0.", map.Get("minVersion")!);
            version = null;
        }

        return spec with { MinVersion = version };
    }

    private static ExpectSpec ReadExpectRegistry(ParseContext ctx, MapReader map, ExpectSpec spec)
    {
        var key = spec.Target.Trim();
        var slash = key.IndexOf('\\');
        var hive = slash < 0 ? key : key[..slash];
        if (slash < 1 || slash == key.Length - 1 || !ExpectHives.Contains(hive, StringComparer.OrdinalIgnoreCase))
        {
            ctx.Error(ParseCodes.InvalidExpectRegistry,
                $"Invalid 'expect[].registry' '{spec.Target}'. Start with a hive ({string.Join(", ", ExpectHives)}) and a key path, for example HKLM\\Software\\Acme.", map.Get("registry")!);
            key = spec.Target;
        }
        else
        {
            key = ExpectHives.First(h => h.Equals(hive, StringComparison.OrdinalIgnoreCase)) + key[slash..];
        }

        var name = map.String("name", allowEmpty: false);
        var value = map.String("equals", allowEmpty: true);
        if (value is not null && name is null)
        {
            ctx.Error(ParseCodes.InvalidValue, "'expect[].equals' needs 'name': it compares a registry value.", map.Get("equals")!);
        }

        return spec with { Target = key, ValueName = name, Value = value };
    }

    private static ExpectSpec ReadExpectRun(ParseContext ctx, MapReader map, ExpectSpec spec) =>
        spec with
        {
            Arguments = map.String("arguments"),
            ExitCode = map.Int("exitCode", 0),
            Contains = map.String("outputContains"),
        };

    private static ExpectSpec ReadExpectHttp(ParseContext ctx, MapReader map, ExpectSpec spec)
    {
        var url = spec.Target.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")
            || !ExpectLocalHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase))
        {
            ctx.Error(ParseCodes.InvalidExpectUrl,
                $"Invalid 'expect[].http' '{spec.Target}'. Use an http:// or https:// URL to localhost, 127.0.0.1 or [::1], for example http://localhost:8080/health.", map.Get("http")!);
        }

        var status = map.Int("status", 200);
        if (status is < 100 or > 599)
        {
            ctx.Error(ParseCodes.ExpectNumberOutOfRange, $"'expect[].status' must be an HTTP status between 100 and 599, not {status}.", map.Get("status")!);
            status = 200;
        }

        return spec with { Target = url, HttpStatus = status };
    }
}
