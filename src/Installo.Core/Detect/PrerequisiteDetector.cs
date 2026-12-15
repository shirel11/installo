using System.Text.Json;
using Installo.Core.Bundle;

namespace Installo.Core.Detect;

/// <summary>
/// Finds the prerequisites a publish folder needs: the .NET shared frameworks named in <c>*.runtimeconfig.json</c> (none for self-contained apps),
/// the Visual C++ runtime for native files that import it without shipping it, WebView2 and the Windows App SDK.
/// </summary>
internal static class PrerequisiteDetector
{
    private static readonly string[] VcRuntimeImports = ["vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll", "msvcp140_1.dll", "msvcp140_2.dll", "concrt140.dll", "vcomp140.dll"];

    // Native files of the .NET runtime itself: they import their own renamed copy of the C++ runtime.
    private static readonly string[] RuntimeNativeFiles = ["coreclr.dll", "clrjit.dll", "clrgc.dll", "hostfxr.dll", "hostpolicy.dll", "mscordaccore.dll", "mscordbi.dll", "mscorrc.dll", "clretwrc.dll", "ucrtbase.dll"];

    // Shared framework name -> catalog id prefix.
    private static readonly Dictionary<string, string> Frameworks = new(StringComparer.Ordinal)
    {
        ["Microsoft.NETCore.App"] = "dotnet-runtime-",
        ["Microsoft.WindowsDesktop.App"] = "dotnet-desktop-",
        ["Microsoft.AspNetCore.App"] = "aspnetcore-",
    };

    public static IEnumerable<Suggestion> Detect(DetectContext ctx)
    {
        if (!ctx.PublishDirExists)
        {
            yield break;
        }

        foreach (var s in DotNet(ctx))
        {
            yield return s;
        }

        foreach (var s in VcRuntime(ctx))
        {
            yield return s;
        }

        foreach (var s in WebView2(ctx))
        {
            yield return s;
        }

        foreach (var s in WindowsAppSdk(ctx))
        {
            yield return s;
        }
    }

    /// <summary>The shared frameworks that framework-dependent apps of the folder need: name -> highest required version.</summary>
    internal static Dictionary<string, (Version Version, string File)> ReadFrameworks(DetectContext ctx, out bool anySelfContained)
    {
        anySelfContained = false;
        var result = new Dictionary<string, (Version, string)>(StringComparer.Ordinal);
        foreach (var file in ctx.TopFiles.Where(f => f.EndsWith(".runtimeconfig.json", StringComparison.OrdinalIgnoreCase)))
        {
            using var document = DetectContext.ReadJson(file);
            if (document is null || !document.RootElement.TryGetProperty("runtimeOptions", out var options) || options.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (options.TryGetProperty("includedFrameworks", out _))
            {
                anySelfContained = true;
                continue;
            }

            var list = new List<JsonElement>();
            if (options.TryGetProperty("framework", out var single) && single.ValueKind == JsonValueKind.Object)
            {
                list.Add(single);
            }

            if (options.TryGetProperty("frameworks", out var many) && many.ValueKind == JsonValueKind.Array)
            {
                list.AddRange(many.EnumerateArray());
            }

            foreach (var framework in list)
            {
                var name = framework.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                var text = framework.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                if (name is null || text is null || !Version.TryParse(text.Split('-')[0], out var version))
                {
                    continue;
                }

                if (!result.TryGetValue(name, out var current) || current.Item1 < version)
                {
                    result[name] = (version, Path.GetFileName(file));
                }
            }
        }

        return result;
    }

    private static IEnumerable<Suggestion> DotNet(DetectContext ctx)
    {
        var catalog = PrerequisiteCatalog.Default;
        foreach (var (name, (version, file)) in ReadFrameworks(ctx, out _).OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (!Frameworks.TryGetValue(name, out var prefix))
            {
                continue;
            }

            var id = prefix + version.Major;
            if (catalog.Find(id) is { } entry)
            {
                yield return new Suggestion(
                    SuggestionKinds.Prerequisite,
                    $"{entry.DisplayName}",
                    $"{file} needs {name} {version.Major}.{version.Minor} and the app is not self-contained, so the machine must have this runtime. Installo then builds a setup.exe that installs it first.",
                    $"prerequisites:\n  - id: {id}\n",
                    SuggestionConfidence.High,
                    "prerequisites");
            }
            else
            {
                yield return new Suggestion(
                    SuggestionKinds.Prerequisite,
                    $"{name} {version.Major}.{version.Minor} runtime (not in the catalog)",
                    $"{file} needs {name} {version.Major}.{version.Minor}, but the prerequisite catalog has no entry for {prefix}{version.Major}. Add a custom prerequisite, or publish the app self-contained.",
                    $"# prerequisites: no catalog entry for {name} {version.Major}.{version.Minor}; add a custom prerequisite with name, url and detect rules.\n",
                    SuggestionConfidence.Low,
                    "prerequisites");
            }
        }
    }

    private static IEnumerable<Suggestion> VcRuntime(DetectContext ctx)
    {
        var shipped = ctx.PeFiles.Keys.Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var users = new List<(string File, bool IsMain)>();
        foreach (var (path, info) in ctx.PeFiles.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(path);
            if (RuntimeNativeFiles.Any(r => string.Equals(r, name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var missing = info.Imports.Where(i => VcRuntimeImports.Contains(i, StringComparer.OrdinalIgnoreCase) && !shipped.Contains(i)).ToList();
            if (missing.Count > 0)
            {
                users.Add((ctx.PublishRelative(path), ctx.MainExe is not null && string.Equals(ctx.PublishRelative(path), ctx.MainExe.Path, StringComparison.OrdinalIgnoreCase)));
            }
        }

        if (users.Count == 0)
        {
            yield break;
        }

        var shown = string.Join(", ", users.Take(3).Select(u => u.File)) + (users.Count > 3 ? $" and {users.Count - 3} more" : "");
        yield return new Suggestion(
            SuggestionKinds.Prerequisite,
            "Microsoft Visual C++ 2015-2022 Redistributable",
            $"{shown} import the Visual C++ runtime (vcruntime140 or msvcp140), and the folder does not contain it.",
            "prerequisites:\n  - id: vcredist-2015-2022\n",
            users.Any(u => u.IsMain) ? SuggestionConfidence.High : SuggestionConfidence.Medium,
            "prerequisites");
    }

    private static IEnumerable<Suggestion> WebView2(DetectContext ctx)
    {
        var hit = ctx.PeFiles.Keys.Select(Path.GetFileName).OfType<string>()
            .FirstOrDefault(n => n.StartsWith("Microsoft.Web.WebView2", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
        hit ??= ctx.PeFiles.Keys.Select(Path.GetFileName).OfType<string>().FirstOrDefault(n => string.Equals(n, "WebView2Loader.dll", StringComparison.OrdinalIgnoreCase));
        if (hit is not null)
        {
            yield return new Suggestion(
                SuggestionKinds.Prerequisite,
                "Microsoft Edge WebView2 Runtime",
                $"{hit} is part of the app: it hosts web content in WebView2, which needs the WebView2 Runtime on the machine (it is built into current Windows 11, but not on every Windows 10).",
                "prerequisites:\n  - id: webview2\n",
                SuggestionConfidence.High,
                "prerequisites");
        }
    }

    private static IEnumerable<Suggestion> WindowsAppSdk(DetectContext ctx)
    {
        var names = ctx.PeFiles.Keys.Select(Path.GetFileName).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var bootstrap = names.FirstOrDefault(n => n.StartsWith("Microsoft.WindowsAppRuntime.Bootstrap", StringComparison.OrdinalIgnoreCase));
        var selfContained = names.Contains("Microsoft.WindowsAppRuntime.dll");
        if (bootstrap is not null && !selfContained)
        {
            yield return new Suggestion(
                SuggestionKinds.Prerequisite,
                "Windows App SDK Runtime",
                $"{bootstrap} is part of the app and the Windows App SDK runtime itself is not shipped, so the app needs the framework package installed. Check that the catalog version matches the SDK version of the project.",
                "prerequisites:\n  - id: windows-app-sdk-2.7\n",
                SuggestionConfidence.Medium,
                "prerequisites");
        }
    }
}
