using System.Text;

namespace Installo.Core.Detect;

/// <summary>What the detectors share: the publish folder, the project (when known), and cached reads of both. Nothing here runs the app.</summary>
internal sealed class DetectContext
{
    private const int MaxPeFiles = 600;
    private static readonly string[] ExecutableExtensions = [".exe", ".dll"];
    private readonly Lazy<IReadOnlyDictionary<string, PeInfo>> _pe;

    public DetectContext(string publishDir, string? projectDir, InspectedProject? project, string? yamlDirectory)
    {
        PublishDir = Path.GetFullPath(publishDir);
        ProjectDir = projectDir;
        Project = project;
        YamlDirectory = yamlDirectory is null ? null : Path.GetFullPath(yamlDirectory);
        Scan = PublishFolderScanner.Scan(PublishDir);
        _pe = new Lazy<IReadOnlyDictionary<string, PeInfo>>(ReadPe);
        MainExe = PickMainExecutable();
    }

    /// <summary>The publish folder (full path).</summary>
    public string PublishDir { get; }

    /// <summary>True when the publish folder exists.</summary>
    public bool PublishDirExists => Scan.Exists;

    /// <summary>The folder of the project file, or null when no project was given.</summary>
    public string? ProjectDir { get; }

    /// <summary>The inspected main project, or null.</summary>
    public InspectedProject? Project { get; }

    /// <summary>Folder of the installo.yaml, or null when the caller did not say.</summary>
    public string? YamlDirectory { get; }

    /// <summary>The scan of the publish folder.</summary>
    public FolderScan Scan { get; }

    /// <summary>The most likely main executable, or null.</summary>
    public ScannedExecutable? MainExe { get; }

    /// <summary>Product name: the project's, else the main executable's version resource, else its file name.</summary>
    public string ProductName => Project?.Product ?? MainExe?.ProductName ?? (MainExe is null ? Project?.Name : Path.GetFileNameWithoutExtension(MainExe.Path)) ?? "My App";

    /// <summary>Top level files of the publish folder (full paths).</summary>
    public IEnumerable<string> TopFiles
    {
        get
        {
            if (!PublishDirExists)
            {
                return [];
            }

            try
            {
                return Directory.EnumerateFiles(PublishDir).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return [];
            }
        }
    }

    /// <summary>Headers of the executables and libraries of the publish folder (top level and one folder down), by full path.</summary>
    public IReadOnlyDictionary<string, PeInfo> PeFiles => _pe.Value;

    /// <summary>Full path of a file in the publish folder, case insensitive, or null.</summary>
    public string? FindTopFile(string name) =>
        TopFiles.FirstOrDefault(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));

    /// <summary>A path relative to the publish folder, with forward slashes.</summary>
    public string PublishRelative(string fullPath) => Path.GetRelativePath(PublishDir, fullPath).Replace('\\', '/');

    /// <summary>A path as the YAML should write it: relative to the YAML folder when known, else to the project folder, else to the publish folder.</summary>
    public string YamlRelative(string fullPath)
    {
        var baseDir = YamlDirectory ?? ProjectDir ?? PublishDir;
        var rel = Path.GetRelativePath(baseDir, fullPath).Replace('\\', '/');
        return rel.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(rel) ? rel : "./" + rel;
    }

    private IReadOnlyDictionary<string, PeInfo> ReadPe()
    {
        var result = new Dictionary<string, PeInfo>(StringComparer.OrdinalIgnoreCase);
        if (!PublishDirExists)
        {
            return result;
        }

        var options = new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = true };
        var folders = new List<string> { PublishDir };
        try
        {
            folders.AddRange(Directory.EnumerateDirectories(PublishDir, "*", options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Subfolders are a bonus.
        }

        foreach (var folder in folders)
        {
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(folder, "*", options).Where(f => ExecutableExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in files)
            {
                if (result.Count >= MaxPeFiles)
                {
                    return result;
                }

                if (PeReader.Read(file) is { } info)
                {
                    result[file] = info;
                }
            }
        }

        return result;
    }

    private ScannedExecutable? PickMainExecutable()
    {
        if (Project?.ExeName is { } exeName)
        {
            var match = Scan.Executables.FirstOrDefault(e => string.Equals(e.Path, exeName, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return Scan.Executables.FirstOrDefault();
    }

    /// <summary>Opens a JSON file leniently (comments and trailing commas allowed). Returns null when it cannot be read.</summary>
    public static System.Text.Json.JsonDocument? ReadJson(string path)
    {
        try
        {
            var options = new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true };
            return System.Text.Json.JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8), options);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }
}

/// <summary>Writes small YAML snippets. Values are always quoted when they are not plain words.</summary>
internal static class YamlSnippet
{
    /// <summary>Quotes a text for use as a YAML value (double quotes, escaped).</summary>
    public static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}
