using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Installo.Core.Detect;

/// <summary>Finds a license file in the publish folder, the project folder or the folder above it.</summary>
internal static partial class LicenseDetector
{
    [GeneratedRegex(@"^(license|licence|eula|copying)([-_. ].*)?\.(rtf|md|txt)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LicenseName();

    public static IEnumerable<Suggestion> Detect(DetectContext ctx)
    {
        var folders = new List<string>();
        if (ctx.PublishDirExists)
        {
            folders.Add(ctx.PublishDir);
        }

        if (ctx.ProjectDir is { } project)
        {
            folders.Add(project);
            if (Path.GetDirectoryName(project) is { } parent)
            {
                folders.Add(parent);
            }
        }

        var candidates = new List<string>();
        foreach (var folder in folders.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                candidates.AddRange(Directory.EnumerateFiles(folder).Where(f => LicenseName().IsMatch(Path.GetFileName(f))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Missing or unreadable folder: nothing to find there.
            }
        }

        // An EULA is written to be accepted by the user, and RTF is what the license page shows best.
        var best = candidates
            .OrderBy(f => Path.GetFileName(f).StartsWith("eula", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(f => Path.GetExtension(f).ToLowerInvariant() switch { ".rtf" => 0, ".md" => 1, _ => 2 })
            .ThenBy(f => f.Length)
            .FirstOrDefault();
        if (best is null)
        {
            yield break;
        }

        var name = Path.GetFileName(best);
        yield return new Suggestion(
            SuggestionKinds.License,
            $"Show {name} on the license page",
            $"{name} was found next to the app. Setting product.license adds a license page that the user must accept.",
            $"product:\n  license: {ctx.YamlRelative(best)}\n",
            Path.GetFileName(best).StartsWith("eula", StringComparison.OrdinalIgnoreCase) ? SuggestionConfidence.High : SuggestionConfidence.Medium,
            "product");
    }
}

/// <summary>The main executable: a shortcut for a desktop app, a PATH entry for a console tool; and the product icon.</summary>
internal static class MainExecutableDetector
{
    public static IEnumerable<Suggestion> Detect(DetectContext ctx)
    {
        if (!ctx.PublishDirExists || ctx.MainExe is not { } main)
        {
            yield break;
        }

        var full = Path.Combine(ctx.PublishDir, main.Path.Replace('/', Path.DirectorySeparatorChar));
        ctx.PeFiles.TryGetValue(full, out var pe);
        var hostedApp = ServiceDetector.Find(ctx) is not null || WebAppDetector.IsWebApp(ctx) || ctx.Project is { AppKind: "worker" };
        var name = ctx.ProductName;
        if (!hostedApp && pe is { IsConsole: true })
        {
            yield return new Suggestion(
                SuggestionKinds.MainExecutable,
                $"Add {main.Path} to PATH",
                $"{main.Path} is a console program, so users run it from a terminal. Adding the install folder to PATH makes it callable from any new terminal.",
                "environment:\n  - name: PATH\n    value: \"[INSTALLDIR]\"\n    action: append\n    system: true\n",
                SuggestionConfidence.Medium,
                "environment");
        }
        else if (!hostedApp)
        {
            yield return new Suggestion(
                SuggestionKinds.MainExecutable,
                $"Start menu shortcut for {main.Path}",
                pe is { IsGui: true }
                    ? $"{main.Path} is the main Windows application of the folder (a GUI program), so users expect a shortcut to start it."
                    : $"{main.Path} is the most likely main executable of the folder.",
                $"shortcuts:\n  - name: {YamlSnippet.Quote(name)}\n    target: {main.Path}\n    location: startMenu\n",
                pe is { IsGui: true } ? SuggestionConfidence.High : SuggestionConfidence.Medium,
                "shortcuts");
        }

        if (Icon(ctx, main) is { } icon)
        {
            yield return icon;
        }
    }

    private static Suggestion? Icon(DetectContext ctx, ScannedExecutable main)
    {
        if (ctx.Project?.Icon is { Length: > 0 } projectIcon && ctx.ProjectDir is { } projectDir)
        {
            var path = Path.GetFullPath(Path.Combine(projectDir, projectIcon.Replace('/', Path.DirectorySeparatorChar)));
            if (File.Exists(path))
            {
                return Make(ctx, path, "the project sets it as ApplicationIcon", SuggestionConfidence.High);
            }
        }

        if (ctx.Scan.Icons.FirstOrDefault() is { } ico)
        {
            return Make(ctx, Path.Combine(ctx.PublishDir, ico.Replace('/', Path.DirectorySeparatorChar)), "it is the .ico file in the publish folder", SuggestionConfidence.Medium);
        }

        return main.HasIcon
            ? Make(ctx, Path.Combine(ctx.PublishDir, main.Path.Replace('/', Path.DirectorySeparatorChar)), $"{main.Path} has an icon resource", SuggestionConfidence.Medium)
            : null;
    }

    private static Suggestion Make(DetectContext ctx, string path, string why, string confidence) => new(
        SuggestionKinds.Icon,
        $"Use {Path.GetFileName(path)} as the product icon",
        $"The icon shows in Apps and Features and on the setup pages; {why}.",
        $"product:\n  icon: {ctx.YamlRelative(path)}\n",
        confidence,
        "product");
}

/// <summary>Config files that people edit: an upgrade must not overwrite their changes.</summary>
internal static class ConfigFileDetector
{
    public static IEnumerable<Suggestion> Detect(DetectContext ctx)
    {
        if (!ctx.PublishDirExists)
        {
            yield break;
        }

        if (ctx.FindTopFile("appsettings.json") is { } settings)
        {
            var pointer = FirstLeaf(settings) ?? "/Logging/LogLevel/Default";
            yield return new Suggestion(
                SuggestionKinds.ConfigFile,
                "appsettings.json: set values at install time",
                "appsettings.json usually holds settings that an administrator edits (connection strings, log levels, URLs). An upgrade replaces the file, so set the values the installer owns with configEdits and let the file otherwise stay as shipped, or take the file out of the files rule and deploy it only on first install.",
                $"configEdits:\n  - file: appsettings.json\n    path: {pointer}\n    value: \"[LOG_LEVEL]\"\n",
                SuggestionConfidence.Medium,
                "configEdits");
        }

        foreach (var config in ctx.TopFiles.Where(f => f.EndsWith(".exe.config", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase).Take(1))
        {
            var key = FirstAppSettingKey(config);
            if (key is null)
            {
                continue;
            }

            var name = Path.GetFileName(config);
            yield return new Suggestion(
                SuggestionKinds.ConfigFile,
                $"{name}: set values at install time",
                $"{name} has application settings that an administrator may edit. An upgrade replaces the file, so set the values the installer owns with configEdits.",
                $"configEdits:\n  - file: {name}\n    format: xml\n    path: \"/configuration/appSettings/add[@key='{key}']/@value\"\n    value: \"[{new string(key.Where(char.IsAsciiLetterOrDigit).ToArray()).ToUpperInvariant()}]\"\n",
                SuggestionConfidence.Low,
                "configEdits");
        }
    }

    /// <summary>The JSON pointer of the first string, number or boolean value in a JSON file (depth first), or null.</summary>
    internal static string? FirstLeaf(string file)
    {
        using var document = DetectContext.ReadJson(file);
        return document is null ? null : Walk(document.RootElement, "");

        static string? Walk(JsonElement element, string pointer)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var property in element.EnumerateObject())
                    {
                        if (Walk(property.Value, pointer + "/" + property.Name.Replace("~", "~0").Replace("/", "~1")) is { } found)
                        {
                            return found;
                        }
                    }

                    return null;
                case JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False:
                    return pointer.Length == 0 ? null : pointer;
                default:
                    return null;
            }
        }
    }

    private static string? FirstAppSettingKey(string file)
    {
        try
        {
            var document = XDocument.Load(file);
            return document.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "appSettings")?.Elements().Where(e => e.Name.LocalName == "add")
                .Select(e => (string?)e.Attribute("key")).FirstOrDefault(k => !string.IsNullOrEmpty(k) && !k.Contains('\''));
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>Binaries without an Authenticode certificate table. Only the PE header is read; no signature is verified.</summary>
internal static class SigningDetector
{
    public static IEnumerable<Suggestion> Detect(DetectContext ctx)
    {
        if (!ctx.PublishDirExists)
        {
            yield break;
        }

        var unsigned = ctx.PeFiles.Where(p => !p.Value.HasSignature).Select(p => p.Key).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (unsigned.Count == 0)
        {
            yield break;
        }

        var main = ctx.MainExe is { } m ? Path.Combine(ctx.PublishDir, m.Path.Replace('/', Path.DirectorySeparatorChar)) : null;
        var mainUnsigned = main is not null && unsigned.Contains(main, StringComparer.OrdinalIgnoreCase);
        var reason = $"{unsigned.Count} of {ctx.PeFiles.Count} executables and libraries have no Authenticode signature"
            + (mainUnsigned ? ", including the main executable" : "")
            + ". Unsigned programs trigger SmartScreen warnings and are blocked by AppLocker and WDAC policies.";
        yield return new Suggestion(
            SuggestionKinds.Signing,
            "Sign the binaries and the MSI",
            reason,
            "signing:\n  provider: certificateStore\n  thumbprint: \"REPLACE_WITH_YOUR_CERTIFICATE_THUMBPRINT\"\n  signFiles: true\n",
            mainUnsigned ? SuggestionConfidence.High : SuggestionConfidence.Medium,
            "signing");
    }
}

/// <summary>The files rule for the publish folder, leaving out the debug symbols.</summary>
internal static class FilesDetector
{
    public static IEnumerable<Suggestion> Detect(DetectContext ctx)
    {
        if (!ctx.PublishDirExists || ctx.YamlDirectory is null)
        {
            yield break;
        }

        var pdb = ctx.TopFiles.Count(f => f.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase));
        var yaml = $"files:\n  - source: {ctx.YamlRelative(ctx.PublishDir)}\n";
        if (pdb > 0)
        {
            yaml += "    exclude: \"*.pdb\"\n";
        }

        yield return new Suggestion(
            SuggestionKinds.Files,
            "Install the publish folder",
            pdb > 0
                ? $"The publish folder holds the app. It also has {pdb} debug symbol file(s) (.pdb) that users do not need."
                : "The publish folder holds the app and everything it needs.",
            yaml,
            SuggestionConfidence.Medium,
            "files");
    }
}
