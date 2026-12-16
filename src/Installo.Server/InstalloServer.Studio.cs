using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Installo.Core.Authoring;
using Installo.Core.Build;
using Installo.Core.Detect;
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

    /// <summary>
    /// Reads the real version of a program for the Product screen ("from the program"): Win32 FileVersion/ProductVersion,
    /// then the assembly version (also of the dll next to a managed apphost). <c>version</c> is null when there is none.
    /// </summary>
    private object DetectVersion(JsonElement p)
    {
        var path = Resolve(BaseFolder(p), RequireText(p, "path"));
        var found = File.Exists(path) ? ExecutableVersionReader.Read(path) : null;
        return JsonSerializer.SerializeToElement(new
        {
            exists = File.Exists(path),
            version = found?.Version,
            source = found?.Source.ToString(),
            file = found?.File,
        }, WithNulls);
    }

    /// <summary>
    /// <c>installo/builtinTexts</c>: every built-in installer text grouped by screen, with its shipped value per language, for the
    /// Translations page. Optional <c>languages</c> (culture names) limits the values; without it every shipped language is returned.
    /// An edit is stored by the Studio as <c>ui.strings.&lt;culture&gt;.&lt;key&gt;</c>.
    /// </summary>
    private static object BuiltInTexts(JsonElement p)
    {
        List<string>? cultures = null;
        if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty("languages", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            cultures = list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToList();
        }

        var groups = BuiltInTextCatalog.Build(cultures);
        return new
        {
            languages = (cultures is null ? Installo.Core.Build.Ui.UiLanguages.All : cultures.Select(Installo.Core.Build.Ui.UiLanguages.Find).OfType<Installo.Core.Build.Ui.UiLanguage>().DistinctBy(l => l.Culture).ToList())
                .Select(l => new { culture = l.Culture, name = l.Name, nativeName = l.NativeName, rtl = l.Rtl }).ToList(),
            groups = groups.Select(g => new { id = g.Id, texts = g.Texts.Select(t => new { key = t.Key, texts = t.Texts }).ToList() }).ToList(),
        };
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

    private const long MaxImageBytes = 2 * 1024 * 1024;

    /// <summary>
    /// Reads an image next to the project (an icon or logo) for Studio, which cannot read files itself. Returns null when
    /// the file is missing, too large or not an image type the web view can show.
    /// </summary>
    private static async Task<object> HashFileAsync(JsonElement p, CancellationToken ct)
    {
        var path = Resolve(BaseFolder(p), RequireText(p, "path"));
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            throw new RpcException(RpcErrors.InvalidParams, $"File not found: '{path}'.");
        }

        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
            return new { sha256 = Convert.ToHexStringLower(hash), size = info.Length };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new RpcException(RpcErrors.OperationFailed, $"The file could not be read: {ex.Message}");
        }
    }

    private object? ReadImage(JsonElement p)
    {
        var path = Resolve(BaseFolder(p), RequireText(p, "path"));
        var mime = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".ico" => "image/x-icon",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".bmp" => "image/bmp",
            ".gif" => "image/gif",
            ".exe" or ".dll" => "image/x-icon",
            _ => null,
        };
        var info = new FileInfo(path);
        var fromExe = Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".dll";
        if (mime is null || !info.Exists || (!fromExe && info.Length > MaxImageBytes))
        {
            return null;
        }

        var bytes = fromExe ? ExeIconReader.ReadIco(path) : File.ReadAllBytes(path);
        return bytes is null ? null : new { mimeType = mime, data = Convert.ToBase64String(bytes) };
    }
}
