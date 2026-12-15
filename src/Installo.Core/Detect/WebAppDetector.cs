using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Installo.Core.Detect;

/// <summary>An address a web app listens on.</summary>
/// <param name="Scheme"><c>http</c> or <c>https</c>.</param>
/// <param name="Host">Host as written: <c>localhost</c>, <c>+</c>, <c>*</c>, an address or a name.</param>
/// <param name="Port">Port.</param>
/// <param name="Source">Where it was read: a file name and the setting.</param>
internal sealed record ListenAddress(string Scheme, string Host, int Port, string Source)
{
    /// <summary>True when only this machine can reach the address.</summary>
    public bool IsLoopback => Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || Host is "127.0.0.1" or "[::1]";
}

/// <summary>
/// Finds ASP.NET Core apps (the <c>Microsoft.AspNetCore.App</c> framework) and the addresses they listen on, from <c>appsettings*.json</c>
/// (<c>Urls</c> and the Kestrel endpoints) and, when the project is known, <c>Properties/launchSettings.json</c>.
/// </summary>
internal static partial class WebAppDetector
{
    [GeneratedRegex(@"^(?<scheme>https?)://(?<host>\[[^\]]+\]|[^:/]+)(?::(?<port>\d+))?(?:/.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Address();

    public static bool IsWebApp(DetectContext ctx)
    {
        if (ctx.Project is { AppKind: "aspnet" })
        {
            return true;
        }

        if (!ctx.PublishDirExists)
        {
            return false;
        }

        foreach (var file in ctx.TopFiles.Where(f => f.EndsWith(".runtimeconfig.json", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                if (File.ReadAllText(file).Contains("Microsoft.AspNetCore.App", StringComparison.Ordinal))
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Unreadable: treat as not a web app.
            }
        }

        return false;
    }

    public static IEnumerable<Suggestion> Detect(DetectContext ctx)
    {
        if (!IsWebApp(ctx))
        {
            yield break;
        }

        var addresses = ReadAddresses(ctx);
        var service = ServiceDetector.Find(ctx);
        var explicitOutside = addresses.Where(a => !a.IsLoopback).ToList();
        var chosen = explicitOutside.Count > 0 ? explicitOutside : addresses;
        var defaulted = chosen.Count == 0;
        if (defaulted)
        {
            chosen = [new ListenAddress("http", "localhost", 5000, "the ASP.NET Core default")];
        }

        var ports = chosen.Select(a => a.Port).Distinct().Order().ToList();
        var portText = ports.Count == 1 ? ports[0].ToString(CultureInfo.InvariantCulture) : YamlSnippet.Quote(string.Join(",", ports));
        var sources = string.Join(", ", chosen.Select(a => a.Source).Distinct().Take(3));
        var local = explicitOutside.Count == 0;
        var product = ctx.ProductName;
        yield return new Suggestion(
            SuggestionKinds.Firewall,
            $"Allow inbound TCP {string.Join(", ", ports)} for the web app",
            local
                ? $"The app is an ASP.NET Core app and the only address found is local ({sources}). Add this rule only if other machines must reach it."
                : $"The app is an ASP.NET Core app that listens on {string.Join(", ", chosen.Select(a => $"{a.Scheme}://{a.Host}:{a.Port}").Distinct().Take(3))} ({sources}), so other machines need an inbound rule.",
            $"firewall:\n  - name: {YamlSnippet.Quote(product + " web")}\n    port: {portText}\n    protocol: tcp\n    direction: in\n    profiles: domain,private\n",
            explicitOutside.Count > 0 && !defaulted ? SuggestionConfidence.High : SuggestionConfidence.Low,
            "firewall");

        var reservations = chosen.Where(a => a.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) || a.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
            .Select(a => $"{a.Scheme.ToLowerInvariant()}://+:{a.Port}/").Distinct().Take(4).ToList();
        yield return new Suggestion(
            SuggestionKinds.UrlReservation,
            "Reserve the URL for a non-admin service account",
            "A URL reservation lets an account without administrator rights listen on these addresses when the app uses HTTP.sys. Kestrel does not need it, so add it only when the app is hosted on HTTP.sys."
                + (service is null ? "" : " The app runs as a service, which is the usual reason to add it."),
            "urlReservations:\n" + string.Concat(reservations.Select(r => $"  - url: {r}\n")),
            SuggestionConfidence.Low,
            "urlReservations");
    }

    private static List<ListenAddress> ReadAddresses(DetectContext ctx)
    {
        var found = new List<ListenAddress>();
        var folders = new List<string>();
        if (ctx.PublishDirExists)
        {
            folders.Add(ctx.PublishDir);
        }

        if (ctx.ProjectDir is { } projectDir && !folders.Contains(projectDir, StringComparer.OrdinalIgnoreCase) && Directory.Exists(projectDir))
        {
            folders.Add(projectDir);
        }

        foreach (var folder in folders)
        {
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(folder, "appsettings*.json").Where(f => !IsDevelopmentSettings(f)).Order(StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in files)
            {
                using var document = DetectContext.ReadJson(file);
                if (document is not null)
                {
                    ReadAppSettings(document.RootElement, Path.GetFileName(file), found);
                }
            }
        }

        if (ctx.ProjectDir is { } dir && Path.Combine(dir, "Properties", "launchSettings.json") is var launch && File.Exists(launch))
        {
            using var document = DetectContext.ReadJson(launch);
            if (document is not null)
            {
                ReadLaunchSettings(document.RootElement, found);
            }
        }

        return found
            .GroupBy(a => (a.Scheme.ToLowerInvariant(), a.Host.ToLowerInvariant(), a.Port))
            .Select(g => g.First())
            .ToList();
    }

    private static bool IsDevelopmentSettings(string file) =>
        Path.GetFileName(file).Contains(".Development.", StringComparison.OrdinalIgnoreCase);

    private static void ReadAppSettings(JsonElement root, string file, List<ListenAddress> found)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var property in root.EnumerateObject())
        {
            if (property.Name.Equals("urls", StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.String)
            {
                AddAll(property.Value.GetString(), $"{file}: Urls", found);
            }
            else if (property.Name.Equals("Kestrel", StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.Object
                && property.Value.TryGetProperty("Endpoints", out var endpoints) && endpoints.ValueKind == JsonValueKind.Object)
            {
                foreach (var endpoint in endpoints.EnumerateObject())
                {
                    if (endpoint.Value.ValueKind == JsonValueKind.Object && endpoint.Value.TryGetProperty("Url", out var url) && url.ValueKind == JsonValueKind.String)
                    {
                        AddAll(url.GetString(), $"{file}: Kestrel:Endpoints:{endpoint.Name}", found);
                    }
                }
            }
        }
    }

    private static void ReadLaunchSettings(JsonElement root, List<ListenAddress> found)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("profiles", out var profiles) || profiles.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var profile in profiles.EnumerateObject())
        {
            if (profile.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var command = profile.Value.TryGetProperty("commandName", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
            if (!string.Equals(command, "Project", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (profile.Value.TryGetProperty("applicationUrl", out var url) && url.ValueKind == JsonValueKind.String)
            {
                AddAll(url.GetString(), $"launchSettings.json: {profile.Name}", found);
            }
        }
    }

    private static void AddAll(string? list, string source, List<ListenAddress> found)
    {
        foreach (var part in (list ?? "").Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Address().Match(part) is not { Success: true } m)
            {
                continue;
            }

            var scheme = m.Groups["scheme"].Value.ToLowerInvariant();
            var port = m.Groups["port"].Success && int.TryParse(m.Groups["port"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var p) ? p : scheme == "https" ? 443 : 80;
            if (port is > 0 and <= 65535)
            {
                found.Add(new ListenAddress(scheme, m.Groups["host"].Value, port, source));
            }
        }
    }
}
