using System.Text.Json;
using System.Text.Json.Serialization;
using Installo.Core.Build;
using Installo.Core.Import;
using Installo.Server.Protocol;

namespace Installo.Server;

public sealed partial class InstalloServer
{
    private const int MaxResolvedFiles = 2000;

    /// <summary>Camel case like the rest of the protocol, but null values stay in the result.</summary>
    private static readonly JsonSerializerOptions WithNulls = new(RpcJson.Options) { DefaultIgnoreCondition = JsonIgnoreCondition.Never };

    /// <summary>The folder that relative paths resolve against: the folder of the document <c>uri</c>, else the working folder.</summary>
    private static string BaseFolder(JsonElement p) =>
        p.GetString("uri") is { } uri ? Path.GetDirectoryName(PathOf(uri)) ?? Environment.CurrentDirectory : Environment.CurrentDirectory;

    private static string RequireText(JsonElement p, string name) =>
        p.GetString(name) is { Length: > 0 } value ? value : throw new RpcException(RpcErrors.InvalidParams, $"'{name}' is required.");

    private static string Resolve(string folder, string path) => Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(folder, path));

    private object InspectProject(JsonElement p)
    {
        var folder = BaseFolder(p);
        var path = Resolve(folder, RequireText(p, "path"));
        try
        {
            var result = DotNetProjectInspector.Inspect(path, folder);
            return JsonSerializer.SerializeToElement(new
            {
                kind = result.Kind,
                main = result.Main,
                projects = result.Projects.Select(x => new
                {
                    x.Path, x.Name, x.AssemblyName, x.OutputType, x.AppKind, x.Product, x.Company, x.Version, x.Description,
                    x.Icon, x.TargetFramework, x.RuntimeIdentifier, x.SelfContained, x.PublishDir, x.PublishDirExists, x.ExeName,
                }),
            }, WithNulls);
        }
        catch (ProjectInspectionException ex)
        {
            throw new RpcException(RpcErrors.InvalidParams, ex.Message);
        }
    }

    private object ScanFolder(JsonElement p)
    {
        var scan = PublishFolderScanner.Scan(Resolve(BaseFolder(p), RequireText(p, "folder")));
        return JsonSerializer.SerializeToElement(new
        {
            exists = scan.Exists,
            fileCount = scan.FileCount,
            totalBytes = scan.TotalBytes,
            executables = scan.Executables.Select(e => new { e.Path, e.ProductName, e.CompanyName, e.FileDescription, e.FileVersion, e.HasIcon }),
            icons = scan.Icons,
        }, WithNulls);
    }

    private object ResolveFiles(JsonElement p)
    {
        var exclude = new List<string>();
        if (p.TryGetProperty("exclude", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            exclude.AddRange(list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!));
        }

        var files = FileSetResolver.Resolve(BaseFolder(p), RequireText(p, "source"), exclude);
        return new { files = files.Take(MaxResolvedFiles).Select(f => new { path = f.Path, size = f.Size }).ToList(), total = files.Count };
    }
}
