using System.Xml;
using System.Xml.Linq;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Import.Wix;

/// <summary>Options for <see cref="WixImporter"/>.</summary>
/// <param name="OutputDirectory">Folder the YAML will be written to. Relative source paths are rebased to it. Null keeps them relative to the WiX source.</param>
/// <param name="Defines">Preprocessor variables (like <c>-d Name=Value</c> of wix.exe), used for <c>$(var.Name)</c>.</param>
/// <param name="YamlFileName">File name of the YAML, used in the report.</param>
public sealed record WixImportOptions(
    string? OutputDirectory = null,
    IReadOnlyDictionary<string, string>? Defines = null,
    string YamlFileName = "installo.yaml");

/// <summary>
/// Imports WiX source (v3, v4, v5 and v6; one .wxs file or a folder of them) into an Installo project, a YAML file and an import report.
/// Written from the public WiX schema documentation; it uses no WiX code or packages.
/// </summary>
public static class WixImporter
{
    /// <summary>Imports a .wxs file, or every .wxs file below a folder.</summary>
    /// <param name="path">A .wxs file or a folder.</param>
    /// <param name="options">Optional settings.</param>
    public static ImportResult Import(string path, WixImportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return new WixSession(path, options ?? new WixImportOptions()).Run();
    }
}

/// <summary>A parsed WiX source file.</summary>
internal sealed record WixDocument(string Path, XDocument Xml)
{
    public string Directory => System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path)) ?? "";

    public bool IsV3 => Xml.Root?.Name.NamespaceName == WixXml.V3;
}

/// <summary>One import run.</summary>
internal sealed partial class WixSession(string inputPath, WixImportOptions options)
{
    private static readonly string[] SkippedFolders = ["bin", "obj", "node_modules", ".git", ".vs"];

    private readonly ImportLog _log = new();
    private readonly YamlNotes _notes = new();
    private readonly List<WixDocument> _docs = [];
    private readonly Dictionary<XDocument, WixDocument> _docOf = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, SourceLocation> _unresolved = new(StringComparer.Ordinal);
    private readonly HashSet<string> _handledVariables = new(StringComparer.Ordinal);

    public ImportResult Run()
    {
        var files = Discover();
        if (files.Count == 0)
        {
            _log.Add(ImportCodes.SourceNotFound, Severity.Error, $"No WiX source (.wxs) found at '{inputPath}'.");
            return Finish(null, "nothing");
        }

        foreach (var file in files)
        {
            Load(file);
        }

        if (_docs.Count == 0)
        {
            return Finish(null, string.Join(", ", files.Select(Path.GetFileName)));
        }

        var project = Build();
        foreach (var (name, where) in _unresolved.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (!_handledVariables.Contains(name))
            {
                _log.Add(ImportCodes.UnresolvedVariable, Severity.Warning,
                    $"The preprocessor variable $({name}) is not defined in the source. It was left as written; pass its value or replace it in the YAML.", where);
            }
        }

        return Finish(project, DescribeSources());
    }

    private string DescribeSources()
    {
        var generation = _docs.Any(d => d.IsV3) ? "WiX v3" : "WiX v4 or later";
        return $"{generation}, {string.Join(", ", _docs.Select(d => $"`{Path.GetFileName(d.Path)}`"))}";
    }

    private ImportResult Finish(InstalloProject? project, string sourceDescription)
    {
        var yaml = "";
        if (project is not null)
        {
            yaml = YamlProjectWriter.Write(project, _notes);
            var check = ProjectLoader.LoadText(yaml, Path.Combine(options.OutputDirectory ?? Directory.GetCurrentDirectory(), options.YamlFileName));
            foreach (var d in check.Diagnostics.Where(d => d.Severity == Severity.Error))
            {
                _log.Add(ImportCodes.GeneratedYamlInvalid, Severity.Error, "The generated YAML does not parse: " + d.Message + " (importer bug).");
            }
        }

        var report = _log.Render(sourceDescription, options.YamlFileName);
        return new ImportResult(yaml, report, project, _log.Items, _log.Diagnostics);
    }

    private List<string> Discover()
    {
        var full = Path.GetFullPath(inputPath);
        if (File.Exists(full))
        {
            return [full];
        }

        if (!Directory.Exists(full))
        {
            return [];
        }

        return Directory.EnumerateFiles(full, "*.wxs", SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(full, f).Split(Path.DirectorySeparatorChar).Any(s => SkippedFolders.Contains(s, StringComparer.OrdinalIgnoreCase)))
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToList();
    }

    private void Load(string file)
    {
        var defines = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in options.Defines ?? new Dictionary<string, string>())
        {
            defines[k] = v;
        }

        var preprocessor = new WixPreprocessor(defines, _log);
        var text = preprocessor.Process(File.ReadAllText(file), file);
        foreach (var (name, where) in preprocessor.Unresolved)
        {
            _unresolved.TryAdd(name, where);
        }

        XDocument xml;
        try
        {
            xml = XDocument.Parse(text, LoadOptions.SetLineInfo);
        }
        catch (XmlException ex)
        {
            _log.Add(ImportCodes.InvalidXml, Severity.Error, "The file is not well-formed XML: " + ex.Message, new SourceLocation(file, ex.LineNumber, ex.LinePosition));
            return;
        }

        if (xml.Root is null || xml.Root.Name.LocalName != "Wix" || !WixXml.IsCore(xml.Root.Name))
        {
            _log.Add(ImportCodes.SourceNotFound, Severity.Warning, "The file is not WiX source (no <Wix> root element in a WiX namespace) and was skipped.", new SourceLocation(file, 1, 1));
            return;
        }

        var doc = new WixDocument(file, xml);
        _docs.Add(doc);
        _docOf[xml] = doc;
    }

    // ---- location and logging helpers ----

    private WixDocument DocOf(XElement e) => _docOf[e.Document!];

    private SourceLocation Loc(XElement e) => new(DocOf(e).Path, e.Line(), e.Column());

    private string Where(XElement e) => $"{Path.GetFileName(DocOf(e).Path)}:{e.Line()}";

    private void Mapped(string area, string message, XElement? e = null) =>
        _log.Mapped(area, message, e is null ? null : Where(e), e is null ? null : Loc(e));

    private void Approx(string area, string message, string? suggestion, XElement? e = null) =>
        _log.Approximated(area, message, suggestion, e is null ? null : Where(e), e is null ? null : Loc(e));

    private void Unmap(string area, string message, string? suggestion, XElement? e = null) =>
        _log.Unmapped(area, message, suggestion, e is null ? null : Where(e), e is null ? null : Loc(e));

    private IEnumerable<XElement> All(string local) =>
        _docs.SelectMany(d => d.Xml.Root!.Descendants().Where(e => e.Is(local)));

    private IEnumerable<XElement> AllExt(string ext, string local) =>
        _docs.SelectMany(d => d.Xml.Root!.Descendants().Where(e => e.IsExt(ext, local)));

    /// <summary>Resolves a $(var.X) in an attribute value that survived preprocessing; returns the text unchanged otherwise.</summary>
    private string Text(string? value) => value ?? "";
}
