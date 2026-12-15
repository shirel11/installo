using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;

namespace Installo.Core.Detect;

/// <summary>Finds apps that are Windows services: a hosting package for services in a <c>deps.json</c>, a project of the service kind, or a <c>ServiceBase</c> reference.</summary>
internal static class ServiceDetector
{
    private const string WindowsServicesPackage = "Microsoft.Extensions.Hosting.WindowsServices";

    /// <summary>The executable (relative to the publish folder) and the evidence, or null when the app is not a service.</summary>
    public static (string Executable, string Evidence)? Find(DetectContext ctx)
    {
        if (ctx.PublishDirExists)
        {
            foreach (var deps in ctx.TopFiles.Where(f => f.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var package = ServicePackageIn(deps);
                if (package is null)
                {
                    continue;
                }

                var exe = Path.GetFileName(deps)[..^".deps.json".Length] + ".exe";
                if (ctx.FindTopFile(exe) is { } found)
                {
                    return (Path.GetFileName(found), $"{Path.GetFileName(deps)} lists {package}");
                }
            }

            foreach (var (path, info) in ctx.PeFiles.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && info.IsManaged && DerivesFromServiceBase(path))
                {
                    return (ctx.PublishRelative(path), $"{Path.GetFileName(path)} references System.ServiceProcess.ServiceBase");
                }
            }
        }

        if (ctx.Project is { AppKind: "service" } project && project.ExeName is { } projectExe)
        {
            return (projectExe, $"the project {project.Name} references {WindowsServicesPackage}");
        }

        return null;
    }

    public static IEnumerable<Suggestion> Detect(DetectContext ctx)
    {
        if (Find(ctx) is not { } service)
        {
            yield break;
        }

        var exeName = Path.GetFileNameWithoutExtension(service.Executable);
        var scanned = ctx.Scan.Executables.FirstOrDefault(e => string.Equals(e.Path, service.Executable, StringComparison.OrdinalIgnoreCase));
        var id = new string(exeName.Where(char.IsAsciiLetterOrDigit).ToArray());
        if (id.Length == 0)
        {
            id = "Service";
        }

        var display = scanned?.ProductName ?? ctx.Project?.Product ?? exeName;
        var yaml = $"services:\n  - name: {id}\n    displayName: {YamlSnippet.Quote(display)}\n";
        if (scanned?.FileDescription is { } description && !string.Equals(description, display, StringComparison.OrdinalIgnoreCase))
        {
            yaml += $"    description: {YamlSnippet.Quote(description)}\n";
        }

        var web = WebAppDetector.IsWebApp(ctx);
        yaml += $"    executable: {service.Executable}\n    account: {(web ? "NetworkService" : "LocalService")}\n    start: delayedAuto\n";
        yield return new Suggestion(
            SuggestionKinds.Service,
            $"Install {service.Executable} as a Windows service",
            $"{service.Evidence}, so the app is meant to run as a Windows service. The entry uses a low privilege account and a delayed automatic start.",
            yaml,
            SuggestionConfidence.High,
            "services");
    }

    private static string? ServicePackageIn(string depsFile)
    {
        using var document = DetectContext.ReadJson(depsFile);
        if (document is null || !document.RootElement.TryGetProperty("libraries", out var libraries) || libraries.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var library in libraries.EnumerateObject())
        {
            if (library.Name.StartsWith(WindowsServicesPackage + "/", StringComparison.OrdinalIgnoreCase))
            {
                return WindowsServicesPackage;
            }
        }

        // The service controller package alone is also used by tools that only control services, so it counts only as a weaker hint.
        return null;
    }

    private static bool DerivesFromServiceBase(string exe)
    {
        try
        {
            using var stream = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata)
            {
                return false;
            }

            var reader = pe.GetMetadataReader();
            foreach (var handle in reader.TypeReferences)
            {
                var type = reader.GetTypeReference(handle);
                if (reader.StringComparer.Equals(type.Name, "ServiceBase") && reader.StringComparer.Equals(type.Namespace, "System.ServiceProcess"))
                {
                    return true;
                }
            }
        }
        catch (Exception ex) when (ex is BadImageFormatException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Not a readable assembly: not a service as far as we can tell.
        }

        return false;
    }
}
