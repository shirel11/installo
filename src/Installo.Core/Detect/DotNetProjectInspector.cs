using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Installo.Core.Detect;

/// <summary>A problem with the file given to <see cref="DotNetProjectInspector"/> (missing, unsupported or unreadable).</summary>
public sealed class ProjectInspectionException(string message) : Exception(message);

/// <summary>What the inspector found about one .NET project. Paths use forward slashes and are relative to the YAML folder.</summary>
/// <param name="Path">Project file.</param>
/// <param name="Name">Project name (file name without extension).</param>
/// <param name="AssemblyName">AssemblyName, or the project name.</param>
/// <param name="OutputType"><c>exe</c>, <c>winexe</c> or <c>library</c>.</param>
/// <param name="AppKind"><c>desktop</c>, <c>console</c>, <c>service</c>, <c>aspnet</c>, <c>worker</c> or <c>library</c>.</param>
/// <param name="Product">Product, or null.</param>
/// <param name="Company">Company, or null.</param>
/// <param name="Version">Version or VersionPrefix, or null.</param>
/// <param name="Description">Description, or null.</param>
/// <param name="Icon">ApplicationIcon, or null.</param>
/// <param name="TargetFramework">The chosen target framework, or null.</param>
/// <param name="RuntimeIdentifier">The chosen runtime identifier, or null.</param>
/// <param name="SelfContained">True when SelfContained is true.</param>
/// <param name="PublishDir">Expected publish folder with a trailing slash.</param>
/// <param name="PublishDirExists">True when that folder exists on disk.</param>
/// <param name="ExeName">AssemblyName plus .exe for exe and winexe, else null.</param>
/// <param name="IsTestProject">True for test projects (not part of the RPC result).</param>
public sealed record InspectedProject(
    string Path,
    string Name,
    string AssemblyName,
    string OutputType,
    string AppKind,
    string? Product,
    string? Company,
    string? Version,
    string? Description,
    string? Icon,
    string? TargetFramework,
    string? RuntimeIdentifier,
    bool SelfContained,
    string PublishDir,
    bool PublishDirExists,
    string? ExeName,
    bool IsTestProject = false);

/// <summary>Result of <see cref="DotNetProjectInspector.Inspect"/>.</summary>
/// <param name="Kind"><c>solution</c> or <c>project</c>.</param>
/// <param name="Main">Index in <paramref name="Projects"/> of the best application project.</param>
/// <param name="Projects">The projects found.</param>
public sealed record ProjectInspection(string Kind, int Main, IReadOnlyList<InspectedProject> Projects);

/// <summary>
/// Reads .sln, .slnx and project files as plain XML (no MSBuild evaluation) and reports what an installer needs to know.
/// </summary>
public static partial class DotNetProjectInspector
{
    private static readonly string[] TestPackagePrefixes = ["xunit", "nunit", "MSTest", "Microsoft.NET.Test.Sdk"];
    private static readonly string[] ProjectExtensions = [".csproj", ".vbproj", ".fsproj"];

    /// <summary>Inspects a solution or project file. Relative output paths are made relative to <paramref name="yamlFolder"/>.</summary>
    /// <exception cref="ProjectInspectionException">The file is missing or not a supported type.</exception>
    public static ProjectInspection Inspect(string path, string yamlFolder)
    {
        var full = System.IO.Path.GetFullPath(path);
        var extension = System.IO.Path.GetExtension(full).ToLowerInvariant();
        var yaml = System.IO.Path.GetFullPath(yamlFolder);
        if (extension is not (".sln" or ".slnx") && !ProjectExtensions.Contains(extension))
        {
            throw new ProjectInspectionException($"'{path}' is not supported. Use a .sln, .slnx, .csproj, .vbproj or .fsproj file.");
        }

        if (!File.Exists(full))
        {
            throw new ProjectInspectionException($"File not found: '{full}'.");
        }

        if (extension is ".sln" or ".slnx")
        {
            var root = System.IO.Path.GetDirectoryName(full)!;
            var list = new List<InspectedProject>();
            foreach (var projectPath in ReadSolution(full, extension).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (File.Exists(projectPath))
                {
                    list.Add(InspectProject(projectPath, yaml, root));
                }
            }

            return new ProjectInspection("solution", PickMain(list), list);
        }

        var one = InspectProject(full, yaml, yaml);
        return new ProjectInspection("project", 0, [one]);
    }

    private static List<string> ReadSolution(string file, string extension)
    {
        var folder = System.IO.Path.GetDirectoryName(file)!;
        var relative = new List<string>();
        try
        {
            if (extension == ".slnx")
            {
                relative.AddRange(XDocument.Load(file).Descendants().Where(e => e.Name.LocalName == "Project")
                    .Select(e => (string?)e.Attribute("Path")).OfType<string>());
            }
            else
            {
                foreach (Match m in SolutionProjectLine().Matches(File.ReadAllText(file)))
                {
                    relative.Add(m.Groups[1].Value);
                }
            }
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException)
        {
            throw new ProjectInspectionException($"'{file}' could not be read: {ex.Message}");
        }

        return relative
            .Where(p => ProjectExtensions.Contains(System.IO.Path.GetExtension(p).ToLowerInvariant()))
            .Select(p => System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, p.Replace('\\', System.IO.Path.DirectorySeparatorChar).Replace('/', System.IO.Path.DirectorySeparatorChar))))
            .ToList();
    }

    [GeneratedRegex(@"^\s*Project\(""\{[^}]*\}""\)\s*=\s*""[^""]*""\s*,\s*""([^""]+)""", RegexOptions.Multiline)]
    private static partial Regex SolutionProjectLine();

    [GeneratedRegex(@"\$\(([A-Za-z0-9_]+)\)")]
    private static partial Regex PropertyReference();

    private static InspectedProject InspectProject(string file, string yamlFolder, string stopFolder)
    {
        XDocument document;
        try
        {
            document = XDocument.Load(file);
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException)
        {
            throw new ProjectInspectionException($"'{file}' could not be read: {ex.Message}");
        }

        var folder = System.IO.Path.GetDirectoryName(file)!;
        var name = System.IO.Path.GetFileNameWithoutExtension(file);
        var props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["MSBuildProjectName"] = name,
            ["MSBuildProjectDirectory"] = folder,
        };
        var references = new List<string>();

        // Directory.Build.props files from the outermost folder down to the project's own, so inner values win.
        var chain = new List<string>();
        for (var dir = new DirectoryInfo(folder); dir is not null; dir = dir.Parent)
        {
            var candidate = System.IO.Path.Combine(dir.FullName, "Directory.Build.props");
            if (File.Exists(candidate))
            {
                chain.Insert(0, candidate);
            }

            if (IsSame(dir.FullName, stopFolder) || IsSame(dir.FullName, yamlFolder)
                || Directory.Exists(System.IO.Path.Combine(dir.FullName, ".git"))
                || dir.EnumerateFiles("*.sln*").Any(f => f.Extension is ".sln" or ".slnx"))
            {
                break;
            }
        }

        foreach (var props1 in chain)
        {
            try
            {
                Collect(XDocument.Load(props1), props, references);
            }
            catch (Exception ex) when (ex is System.Xml.XmlException or IOException)
            {
                // A broken props file is ignored: the project's own values still count.
            }
        }

        Collect(document, props, references);
        var sdk = (string?)document.Root?.Attribute("Sdk")
            ?? document.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "Sdk")?.Attribute("Name")?.Value ?? "";

        string? Get(string key) => props.TryGetValue(key, out var raw) && Expand(raw, props) is { Length: > 0 } v ? v : null;

        var isWeb = sdk.Contains("Microsoft.NET.Sdk.Web", StringComparison.OrdinalIgnoreCase);
        var isWorker = sdk.Contains("Microsoft.NET.Sdk.Worker", StringComparison.OrdinalIgnoreCase);
        var hasServices = references.Any(r => r.Equals("Microsoft.Extensions.Hosting.WindowsServices", StringComparison.OrdinalIgnoreCase));
        var outputRaw = Get("OutputType");
        var output = outputRaw?.ToLowerInvariant() switch
        {
            "winexe" => "winexe",
            "exe" => "exe",
            "library" => "library",
            _ => isWeb || isWorker ? "exe" : "library",
        };
        var desktop = output == "winexe" || IsTrue(Get("UseWPF")) || IsTrue(Get("UseWindowsForms"));
        var appKind = isWeb ? "aspnet"
            : hasServices ? "service"
            : isWorker ? "worker"
            : desktop && output != "library" ? "desktop"
            : output == "exe" ? "console"
            : "library";
        var isTest = IsTrue(Get("IsTestProject"))
            || name.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".Test", StringComparison.OrdinalIgnoreCase)
            || references.Any(r => TestPackagePrefixes.Any(t => r.StartsWith(t, StringComparison.OrdinalIgnoreCase)));

        var tfm = Pick(Get("TargetFramework") ?? Get("TargetFrameworks"), preferWindows: true);
        var rid = Pick(Get("RuntimeIdentifier") ?? Get("RuntimeIdentifiers"), preferWindows: false);
        props["TargetFramework"] = tfm ?? "";
        props["RuntimeIdentifier"] = rid ?? "";
        props.TryAdd("Configuration", "Release");

        var assembly = Get("AssemblyName") ?? name;
        var publish = Get("PublishDir");
        string publishFull;
        if (publish is not null && !publish.Contains("$(", StringComparison.Ordinal))
        {
            publishFull = System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, publish.Replace('/', '\\')));
        }
        else
        {
            var parts = new List<string> { folder, "bin", "Release" };
            if (tfm is not null) { parts.Add(tfm); }
            if (rid is not null) { parts.Add(rid); }
            parts.Add("publish");
            publishFull = System.IO.Path.GetFullPath(System.IO.Path.Combine([.. parts]));
        }

        var icon = Get("ApplicationIcon");
        return new InspectedProject(
            Rel(yamlFolder, file),
            name,
            assembly,
            output,
            appKind,
            Get("Product"),
            Get("Company"),
            Get("Version") ?? Get("VersionPrefix"),
            Get("Description"),
            icon is null ? null : Rel(yamlFolder, System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, icon.Replace('/', '\\')))),
            tfm,
            rid,
            IsTrue(Get("SelfContained")),
            Rel(yamlFolder, publishFull).TrimEnd('/') + "/",
            Directory.Exists(publishFull),
            output is "exe" or "winexe" ? assembly + ".exe" : null,
            isTest);
    }

    private static bool IsSame(string a, string b) =>
        string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    private static void Collect(XDocument document, Dictionary<string, string> props, List<string> references)
    {
        foreach (var group in document.Root?.Elements().Where(e => e.Name.LocalName == "PropertyGroup" && e.Attribute("Condition") is null) ?? [])
        {
            foreach (var p in group.Elements())
            {
                if (p.Attribute("Condition") is null)
                {
                    props[p.Name.LocalName] = p.Value.Trim();
                }
            }
        }

        foreach (var r in document.Descendants().Where(e => e.Name.LocalName == "PackageReference"))
        {
            if (((string?)r.Attribute("Include") ?? (string?)r.Attribute("Update")) is { } id)
            {
                references.Add(id);
            }
        }
    }

    private static string Expand(string value, Dictionary<string, string> props)
    {
        for (var i = 0; i < 5 && value.Contains("$(", StringComparison.Ordinal); i++)
        {
            var next = PropertyReference().Replace(value, m => props.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);
            if (next == value)
            {
                break;
            }

            value = next;
        }

        return value.Trim();
    }

    private static string? Pick(string? list, bool preferWindows)
    {
        var items = list?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (items is not { Length: > 0 })
        {
            return null;
        }

        return (preferWindows ? items.FirstOrDefault(i => i.Contains("windows", StringComparison.OrdinalIgnoreCase)) : null) ?? items[0];
    }

    private static bool IsTrue(string? value) => string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);

    private static string Rel(string baseFolder, string path)
    {
        var rel = System.IO.Path.GetRelativePath(baseFolder, path);
        return rel.Replace('\\', '/');
    }

    private static int PickMain(List<InspectedProject> list)
    {
        if (list.Count == 0)
        {
            return 0;
        }

        var best = 0;
        var bestScore = int.MinValue;
        for (var i = 0; i < list.Count; i++)
        {
            var score = Score(list[i]);
            if (score > bestScore)
            {
                best = i;
                bestScore = score;
            }
        }

        return best;
    }

    private static int Score(InspectedProject p)
    {
        var score = p.AppKind switch { "desktop" => 6, "console" => 5, "service" => 4, "aspnet" => 4, "worker" => 3, _ => 1 };
        return p.IsTestProject ? score - 10 : score;
    }
}
