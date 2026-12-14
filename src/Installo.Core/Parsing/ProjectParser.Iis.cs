using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

/// <summary>Diagnostic codes of the <c>iis:</c> section (INS1090 to INS1099).</summary>
public static class IisParseCodes
{
    /// <summary>An application pool is not valid (name, runtime, pipeline, identity, start mode or a time value).</summary>
    public const string InvalidAppPool = "INS1090";

    /// <summary>An account identity has no password property, the password is not a <c>[PROPERTY]</c> reference, or a built-in identity has a password.</summary>
    public const string InvalidPoolPassword = "INS1091";

    /// <summary>A site, application or virtual directory is not valid (name, URL path, physical path or type).</summary>
    public const string InvalidSite = "INS1092";

    /// <summary>A binding is not valid (protocol, address, port, host name or certificate).</summary>
    public const string InvalidBinding = "INS1093";

    /// <summary>A pool, site or application is defined twice.</summary>
    public const string DuplicateIisItem = "INS1094";

    /// <summary>Warning: a pool runs as LocalSystem.</summary>
    public const string PoolRunsAsLocalSystem = "INS1095";
}

// Reader of the iis section: appPools, sites, applications. Mistakes become line-numbered diagnostics; nothing throws.
public static partial class ProjectParser
{
    private enum IisExisting { Fail, Reuse }

    private enum IisApplicationType { Application, VirtualDirectory }

    private static readonly Regex IisPropertyReference = new(@"^\[(?<name>[A-Z_][A-Z0-9_.]*)\]$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex IisNamePattern = new(@"^[A-Za-z0-9 ._-]{1,64}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex IisUrlPathPattern = new(@"^(/[A-Za-z0-9._~ -]+)+$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex IisHostPattern = new(@"^(\*\.)?[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex IisThumbprintPattern = new(@"^[0-9A-Fa-f]{40}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex IisTimePattern = new(@"^([01][0-9]|2[0-3]):[0-5][0-9]$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static IisSpec ReadIis(ParseContext ctx, YamlMappingNode? node, IReadOnlySet<string> featureIds)
    {
        if (node is null)
        {
            return new IisSpec();
        }

        var map = new MapReader(ctx, node, "iis", "appPools", "sites", "applications");
        var pools = ReadList(map.Seq("appPools"), n => ReadIisPool(ctx, n, featureIds));
        var sites = ReadList(map.Seq("sites"), n => ReadIisSite(ctx, n, featureIds));
        var applications = ReadList(map.Seq("applications"), n => ReadIisApplication(ctx, n, featureIds));

        CheckIisDuplicates(ctx, map.Seq("appPools"), pools.Select(p => p.Name), "application pool");
        CheckIisDuplicates(ctx, map.Seq("sites"), sites.Select(s => s.Name), "site");
        CheckIisDuplicates(ctx, map.Seq("applications"), applications.Select(a => a.Site + a.Path), "application or virtual directory");
        return new IisSpec { AppPools = pools, Sites = sites, Applications = applications };
    }

    private static void CheckIisDuplicates(ParseContext ctx, YamlSequenceNode? seq, IEnumerable<string> keys, string what)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = keys.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            if (!seen.Add(list[i]))
            {
                // The item list skips items that failed to parse, so the index may be off in that case; the sequence node is a good enough anchor.
                ctx.Error(IisParseCodes.DuplicateIisItem, $"The {what} '{list[i]}' is defined twice. Names must be unique (ignoring case).", seq!);
            }
        }
    }

    private static string? IisFeature(ParseContext ctx, MapReader map, IReadOnlySet<string> featureIds)
    {
        var feature = map.String("feature");
        if (feature is not null && !featureIds.Contains(feature) && map.Get("feature") is { } node)
        {
            ctx.Error(ParseCodes.UnknownFeature, $"Unknown feature '{feature}'. Declared features: {string.Join(", ", featureIds)}.", node);
        }

        return feature;
    }

    private static IisAppPoolSpec? ReadIisPool(ParseContext ctx, YamlNode item, IReadOnlySet<string> featureIds)
    {
        if (!AsMap(ctx, item, "iis.appPools", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "iis.appPools[]", "name", "managedRuntime", "pipeline", "identity", "password", "startMode",
            "idleTimeoutMinutes", "recycleMinutes", "recycleAt", "existing", "feature");
        var name = map.String("name", required: true);
        if (name is not null && !IisNamePattern.IsMatch(name))
        {
            ctx.Error(IisParseCodes.InvalidAppPool, $"Invalid application pool name '{name}'. Use letters, digits, space, '.', '_' and '-', at most 64 characters.", map.Get("name")!);
        }

        var runtime = IisChoice(ctx, map, "managedRuntime", "none", ["none", "v4.0"], IisParseCodes.InvalidAppPool);
        var pipeline = IisChoice(ctx, map, "pipeline", "integrated", ["integrated", "classic"], IisParseCodes.InvalidAppPool);
        var startMode = IisChoice(ctx, map, "startMode", "onDemand", ["onDemand", "alwaysRunning"], IisParseCodes.InvalidAppPool);
        var existing = map.Enum("existing", IisExisting.Fail);

        var identity = map.String("identity") ?? "ApplicationPoolIdentity";
        var builtIn = IisSpecNames.NormalizeBuiltIn(identity);
        string? passwordProperty = null;
        var passwordText = map.String("password");
        if (builtIn is not null)
        {
            identity = builtIn;
            if (passwordText is not null)
            {
                ctx.Error(IisParseCodes.InvalidPoolPassword, $"The built-in identity {builtIn} has no password. Remove 'password', or set 'identity' to an account such as ACME\\svc.", map.Get("password")!);
            }

            if (builtIn == "LocalSystem")
            {
                ctx.Warning(IisParseCodes.PoolRunsAsLocalSystem,
                    "The application pool runs as LocalSystem, which has full control of the computer. Prefer ApplicationPoolIdentity and grant it only the folders it needs (see 'permissions').",
                    map.Get("identity")!);
            }
        }
        else
        {
            if (!IsIisAccount(identity))
            {
                ctx.Error(IisParseCodes.InvalidAppPool,
                    $"Invalid identity '{identity}'. Use ApplicationPoolIdentity, LocalService, NetworkService, LocalSystem, or an account written DOMAIN\\user, .\\user or user@domain.",
                    map.Get("identity")!);
            }

            var reference = passwordText is null ? null : IisPropertyReference.Match(passwordText);
            if (passwordText is null)
            {
                ctx.Error(IisParseCodes.InvalidPoolPassword,
                    $"The identity '{identity}' needs a password. Set 'password' to a property such as \"[POOL_PASSWORD]\" and pass its value on the msiexec command line.", map.Get("identity")!);
            }
            else if (!reference!.Success)
            {
                ctx.Error(IisParseCodes.InvalidPoolPassword,
                    "Do not write the password in the YAML file. Set 'password' to a property written as \"[POOL_PASSWORD]\" (upper case) and pass its value at install time.", map.Get("password")!);
            }
            else
            {
                passwordProperty = reference.Groups["name"].Value;
            }
        }

        var idle = ReadIisMinutes(ctx, map, "idleTimeoutMinutes", 43200);
        var recycle = ReadIisMinutes(ctx, map, "recycleMinutes", 525600);
        var recycleAt = map.StringList("recycleAt").Select(t => t.Trim()).ToList();
        foreach (var time in recycleAt.Where(t => !IisTimePattern.IsMatch(t)))
        {
            ctx.Error(IisParseCodes.InvalidAppPool, $"Invalid recycle time '{time}'. Use HH:mm, for example 03:00.", map.Get("recycleAt")!);
        }

        return name is null
            ? null
            : new IisAppPoolSpec(name)
            {
                ManagedRuntime = runtime,
                Pipeline = pipeline,
                Identity = identity,
                PasswordProperty = passwordProperty,
                StartMode = startMode,
                IdleTimeoutMinutes = idle,
                RecycleMinutes = recycle,
                RecycleAt = recycleAt,
                Existing = MapReader.Display(existing),
                Feature = IisFeature(ctx, map, featureIds),
            };
    }

    private static string IisChoice(ParseContext ctx, MapReader map, string key, string defaultValue, string[] allowed, string code)
    {
        var text = map.String(key);
        if (text is null)
        {
            return defaultValue;
        }

        var match = allowed.FirstOrDefault(a => a.Equals(text, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            ctx.Error(code, $"Invalid value '{text}' for '{map.Path}.{key}'. Valid values: {string.Join(", ", allowed)}.", map.Get(key)!);
            return defaultValue;
        }

        return match;
    }

    private static int? ReadIisMinutes(ParseContext ctx, MapReader map, string key, int max)
    {
        if (map.Get(key) is not { } node)
        {
            return null;
        }

        var value = map.Int(key, -1);
        if (value < 0)
        {
            return null; // map.Int reported the problem when the text was not a number; a missing value cannot get here
        }

        if (value > max)
        {
            ctx.Error(IisParseCodes.InvalidAppPool, $"'{map.Path}.{key}' is too large ({value}). The maximum is {max} minutes.", node);
            return null;
        }

        return value;
    }

    private static bool IsIisAccount(string identity)
    {
        if (IisPropertyReference.IsMatch(identity))
        {
            return true;
        }

        var parts = identity.Split('\\');
        if (parts.Length == 2)
        {
            return parts[0].Length > 0 && parts[1].Length > 0 && !identity.Contains('/') && !identity.Contains(' ');
        }

        var at = identity.IndexOf('@', StringComparison.Ordinal);
        return parts.Length == 1 && at > 0 && at < identity.Length - 1;
    }

    private static IisSiteSpec? ReadIisSite(ParseContext ctx, YamlNode item, IReadOnlySet<string> featureIds)
    {
        if (!AsMap(ctx, item, "iis.sites", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "iis.sites[]", "name", "path", "appPool", "bindings", "existing", "feature");
        var name = map.String("name", required: true);
        if (name is not null && !IisNamePattern.IsMatch(name))
        {
            ctx.Error(IisParseCodes.InvalidSite, $"Invalid site name '{name}'. Use letters, digits, space, '.', '_' and '-', at most 64 characters.", map.Get("name")!);
        }

        var path = ReadIisFolder(ctx, map, "path");
        var appPool = ReadIisPoolName(ctx, map);
        var bindingsNode = map.Seq("bindings");
        var bindings = ReadList(bindingsNode, n => ReadIisBinding(ctx, n));
        if (bindingsNode is null || bindingsNode.Children.Count == 0)
        {
            if (map.Get("bindings") is null)
            {
                ctx.Error(IisParseCodes.InvalidBinding, "A site needs at least one binding, for example: bindings: [ { protocol: http, port: 8080 } ].", node);
            }
            else if (bindingsNode is not null)
            {
                ctx.Error(IisParseCodes.InvalidBinding, "A site needs at least one binding.", bindingsNode);
            }
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in bindings)
        {
            if (!seen.Add($"{b.Protocol}|{b.Ip}|{b.Port}|{b.Host}"))
            {
                ctx.Error(IisParseCodes.InvalidBinding, $"The binding {b.Protocol}://{b.Host ?? "*"}:{b.Port} is listed twice.", bindingsNode!);
            }
        }

        var existing = map.Enum("existing", IisExisting.Fail);
        return name is null || path is null
            ? null
            : new IisSiteSpec(name, path)
            {
                AppPool = appPool,
                Bindings = bindings,
                Existing = MapReader.Display(existing),
                Feature = IisFeature(ctx, map, featureIds),
            };
    }

    private static string? ReadIisPoolName(ParseContext ctx, MapReader map)
    {
        var pool = map.String("appPool");
        if (pool is not null && !IisNamePattern.IsMatch(pool))
        {
            ctx.Error(IisParseCodes.InvalidSite, $"Invalid application pool name '{pool}'.", map.Get("appPool")!);
        }

        return pool;
    }

    /// <summary>Reads a folder below the install folder: relative, no '..', optionally written with a leading <c>[INSTALLDIR]</c>. Returns it with backslashes, or "." for the install folder.</summary>
    private static string? ReadIisFolder(ParseContext ctx, MapReader map, string key)
    {
        var text = map.String(key, required: true);
        if (text is null)
        {
            return null;
        }

        var relative = text.Trim();
        if (relative is "." or ".\\" or "./")
        {
            return ".";
        }

        if (relative.StartsWith("[INSTALLDIR]", StringComparison.OrdinalIgnoreCase))
        {
            relative = relative["[INSTALLDIR]".Length..];
        }

        var rooted = relative.StartsWith('\\') || relative.StartsWith('/');
        relative = relative.Replace('/', '\\').Trim('\\');
        var segments = relative.Length == 0 ? [] : relative.Split('\\');
        var bad = rooted || Path.IsPathRooted(relative) || relative.Contains(':') || relative.Contains('[') || segments.Any(s => s is "" or "." or ".." || s.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0);
        if (bad)
        {
            ctx.Error(IisParseCodes.InvalidSite,
                $"Invalid folder '{text}'. Use a folder below the install folder, for example web or [INSTALLDIR]web (not an absolute path, and no '..').", map.Get(key)!);
            return null;
        }

        return relative.Length == 0 ? "." : relative;
    }

    private static IisBindingSpec? ReadIisBinding(ParseContext ctx, YamlNode item)
    {
        if (!AsMap(ctx, item, "iis.sites[].bindings", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "iis.sites[].bindings[]", "protocol", "ip", "port", "host", "certificate", "certificateStore", "requireSni");
        var protocol = IisChoice(ctx, map, "protocol", "http", ["http", "https"], IisParseCodes.InvalidBinding);
        var https = protocol == "https";

        var port = map.String("port") ?? (https ? "443" : "80");
        if (!IisPropertyReference.IsMatch(port) && !(port.All(char.IsAsciiDigit) && int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number is >= 1 and <= 65535))
        {
            ctx.Error(IisParseCodes.InvalidBinding, $"Invalid port '{port}'. Use a number from 1 to 65535 or a property such as \"[HTTP_PORT]\".", (map.Get("port") ?? node));
        }

        var ip = map.String("ip") ?? "*";
        if (ip != "*" && !IPAddress.TryParse(ip, out _))
        {
            ctx.Error(IisParseCodes.InvalidBinding, $"Invalid address '{ip}'. Use * for all addresses, or an IPv4 or IPv6 address.", map.Get("ip")!);
        }

        var host = map.String("host");
        if (host is not null && !IisPropertyReference.IsMatch(host) && !IisHostPattern.IsMatch(host))
        {
            ctx.Error(IisParseCodes.InvalidBinding, $"Invalid host name '{host}'. Use a name such as www.example.com or *.example.com.", map.Get("host")!);
        }

        var certificate = map.String("certificate");
        if (https && certificate is null)
        {
            ctx.Error(IisParseCodes.InvalidBinding,
                "An https binding needs 'certificate': the 40 digit thumbprint of a certificate in the computer store, or a property such as \"[CERT_THUMBPRINT]\".", node);
        }
        else if (!https && (certificate is not null || map.Get("requireSni") is not null || map.Get("certificateStore") is not null))
        {
            ctx.Error(IisParseCodes.InvalidBinding, "'certificate', 'certificateStore' and 'requireSni' only apply to an https binding.", (map.Get("certificate") ?? map.Get("requireSni") ?? map.Get("certificateStore"))!);
        }
        else if (certificate is not null)
        {
            var cleaned = certificate.Replace(" ", "", StringComparison.Ordinal);
            if (!IisPropertyReference.IsMatch(cleaned) && !IisThumbprintPattern.IsMatch(cleaned))
            {
                ctx.Error(IisParseCodes.InvalidBinding, $"Invalid certificate '{certificate}'. Use a 40 digit SHA-1 thumbprint or a property such as \"[CERT_THUMBPRINT]\".", map.Get("certificate")!);
            }

            certificate = cleaned;
        }

        var store = IisChoice(ctx, map, "certificateStore", "My", ["My", "WebHosting"], IisParseCodes.InvalidBinding);
        var sni = map.Bool("requireSni", false);
        if (sni && host is null)
        {
            ctx.Error(IisParseCodes.InvalidBinding, "'requireSni' needs a 'host' (SNI selects the certificate by host name).", map.Get("requireSni")!);
        }

        return new IisBindingSpec(protocol) { Ip = ip, Port = port, Host = host, Certificate = certificate, CertificateStore = store, RequireSni = sni };
    }

    private static IisApplicationSpec? ReadIisApplication(ParseContext ctx, YamlNode item, IReadOnlySet<string> featureIds)
    {
        if (!AsMap(ctx, item, "iis.applications", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "iis.applications[]", "site", "path", "physicalPath", "appPool", "type", "existing", "feature");
        var site = map.String("site", required: true);
        if (site is not null && !IisNamePattern.IsMatch(site))
        {
            ctx.Error(IisParseCodes.InvalidSite, $"Invalid site name '{site}'. Write the name of the site, for example Default Web Site.", map.Get("site")!);
        }

        var path = map.String("path", required: true);
        if (path is not null && (!IisUrlPathPattern.IsMatch(path) || path.Split('/').Any(segment => segment is "." or "..")))
        {
            ctx.Error(IisParseCodes.InvalidSite, $"Invalid URL path '{path}'. It starts with '/' and has no trailing '/', for example /acme.", map.Get("path")!);
        }

        var physical = ReadIisFolder(ctx, map, "physicalPath");
        var type = map.Enum("type", IisApplicationType.Application);
        var appPool = ReadIisPoolName(ctx, map);
        if (type == IisApplicationType.VirtualDirectory && appPool is not null)
        {
            ctx.Error(IisParseCodes.InvalidSite, "A virtual directory has no application pool (it uses the pool of its application). Remove 'appPool' or set 'type: application'.", map.Get("appPool")!);
        }

        var existing = map.Enum("existing", IisExisting.Fail);
        return site is null || path is null || physical is null
            ? null
            : new IisApplicationSpec(site, path, physical)
            {
                AppPool = appPool,
                Type = MapReader.Display(type),
                Existing = MapReader.Display(existing),
                Feature = IisFeature(ctx, map, featureIds),
            };
    }
}
