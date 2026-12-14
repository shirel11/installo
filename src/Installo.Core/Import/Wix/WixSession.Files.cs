using System.Text.RegularExpressions;
using System.Xml.Linq;
using Installo.Core.Ids;
using Installo.Core.Model;

namespace Installo.Core.Import.Wix;

// Components, features and the files they install, collapsed into folder sources where possible.
internal sealed partial class WixSession
{
    /// <summary>Folders with at least this many files and no readable disk copy are collapsed into one folder source.</summary>
    private const int CollapseThreshold = 5;

    private sealed class CompInfo(XElement element)
    {
        public XElement Element { get; } = element;
        public string? DirectoryId { get; set; }
        public List<string> Features { get; } = [];
        public bool Included { get; set; } = true;
    }

    private sealed class FileRec
    {
        public required string Id { get; init; }
        public required XElement Element { get; init; }
        public required CompInfo Component { get; init; }
        public required string Source { get; init; }
        public required bool Placeholder { get; init; }
        public required string Name { get; init; }
        public string? Rel { get; set; }
        public List<string>? DirectorySegments { get; set; }
        public string? Feature { get; set; }
        public string DocumentDirectory { get; init; } = "";
    }

    private readonly List<CompInfo> _components = [];
    private readonly Dictionary<XElement, CompInfo> _compOf = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, XElement> _componentById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, XElement> _groupById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FileRec> _fileById = new(StringComparer.Ordinal);
    private readonly List<FileRec> _files = [];
    private readonly List<XElement> _featureElements = [];
    private readonly Dictionary<string, string> _featureIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Path, string Directory)> _icons = new(StringComparer.Ordinal);
    private readonly List<FileSet> _fileSets = [];
    private bool _hasFeatureElements;

    private void IndexComponents()
    {
        foreach (var icon in All("Icon"))
        {
            if (icon.A("Id") is { } iconId && (icon.A("SourceFile") ?? icon.A("Source")) is { } iconPath)
            {
                _icons.TryAdd(iconId, (iconPath, DocOf(icon).Directory));
            }
        }

        foreach (var g in All("ComponentGroup"))
        {
            if (g.A("Id") is { } id)
            {
                _groupById.TryAdd(id, g);
            }
        }

        foreach (var c in All("Component").Concat(All("Files")))
        {
            var info = new CompInfo(c) { DirectoryId = DirectoryOf(c) };
            _components.Add(info);
            _compOf[c] = info;
            if (c.Is("Component") && c.A("Id") is { } id)
            {
                _componentById.TryAdd(id, c);
            }
        }

        // Feature membership: every ComponentRef and ComponentGroupRef below a Feature or FeatureRef.
        _hasFeatureElements = All("Feature").Any();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var feature in All("Feature"))
        {
            _featureElements.Add(feature);
            if (feature.A("Id") is { } rawId)
            {
                _featureIds[rawId] = MsiIdentifier.IsValid(rawId) ? rawId : MsiIdentifier.Create(rawId, used);
                used.Add(_featureIds[rawId]);
            }
        }

        foreach (var holder in All("Feature").Concat(All("FeatureRef")))
        {
            if (holder.A("Id") is not { } featureRawId || !_featureIds.TryGetValue(featureRawId, out var featureId))
            {
                continue;
            }

            foreach (var element in holder.Elements())
            {
                foreach (var member in MembersOf(element, []))
                {
                    if (_compOf.TryGetValue(member, out var info) && !info.Features.Contains(featureId))
                    {
                        info.Features.Add(featureId);
                    }
                }
            }
        }

        foreach (var info in _components.Where(c => _hasFeatureElements && c.Features.Count == 0))
        {
            info.Included = false;
            Approx("Features", $"{Describe(info.Element)} is not referenced by any feature, so WiX would not install it. It was left out.",
                "Add it to a feature in WiX, or add its files to the YAML manually.", info.Element);
        }
    }

    private IEnumerable<XElement> MembersOf(XElement e, HashSet<XElement> visited)
    {
        if (e.IsAny("Component", "Files"))
        {
            yield return e;
        }
        else if (e.Is("ComponentRef") && e.A("Id") is { } cid && _componentById.TryGetValue(cid, out var comp))
        {
            yield return comp;
        }
        else if (e.Is("ComponentGroup") || e.Is("ComponentGroupRef"))
        {
            XElement? group = e.Is("ComponentGroup") ? e : (e.A("Id") is { } gid && _groupById.TryGetValue(gid, out var found) ? found : null);
            if (group is not null && visited.Add(group))
            {
                foreach (var child in group.Elements())
                {
                    foreach (var m in MembersOf(child, visited))
                    {
                        yield return m;
                    }
                }
            }
        }
    }

    private static string Describe(XElement e) =>
        e.Is("Files") ? "A <Files> harvest" : $"Component '{e.A("Id") ?? "(no id)"}'";

    private Dictionary<string, int> CountFilesByDirectory()
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var c in _components.Where(c => c.Included && c.DirectoryId is not null))
        {
            var n = c.Element.Is("Files") ? 20 : c.Element.Kids("File").Count();
            counts[c.DirectoryId!] = counts.GetValueOrDefault(c.DirectoryId!) + n;
        }

        return counts;
    }

    private string? FeatureOf(CompInfo c) =>
        c.Features.Count == 0 || !_hasFeatureElements ? null : c.Features[0];

    private List<FileSet> BuildFiles()
    {
        var outside = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var c in _components.Where(c => c.Included))
        {
            var folders = RelativeToInstallDir(c.DirectoryId);
            if (c.Features.Count > 1)
            {
                Approx("Features", $"{Describe(c.Element)} belongs to several features ({string.Join(", ", c.Features)}); it was assigned to '{c.Features[0]}'.",
                    "Installo files belong to exactly one feature.", c.Element);
            }

            if (c.Element.Is("Files"))
            {
                AddFilesHarvest(c, folders);
                continue;
            }

            foreach (var f in c.Element.Kids("File"))
            {
                var name = WixXml.LongName(f.A("Name") ?? f.A("LongName") ?? BaseName(f.A("Source") ?? ""));
                var rawSource = f.A("Source") ?? f.A("Name") ?? name;
                var (source, placeholder) = ResolveSource(rawSource, f);
                var sourceName = BaseName(source);
                if (sourceName.Length > 0 && !string.Equals(sourceName, name, StringComparison.OrdinalIgnoreCase))
                {
                    Approx("Files", $"File '{name}' is renamed on install (source file '{sourceName}'). Installo installs files under their source name.",
                        $"Rename the file in your build output to '{name}'.", f);
                    name = sourceName;
                }

                var rec = new FileRec
                {
                    Id = f.A("Id") ?? name,
                    Element = f,
                    Component = c,
                    Source = source,
                    Placeholder = placeholder,
                    Name = name,
                    DirectorySegments = folders,
                    Rel = folders is null ? null : string.Join('\\', folders.Append(name)),
                    Feature = FeatureOf(c),
                    DocumentDirectory = DocOf(f).Directory,
                };
                _files.Add(rec);
                _fileById.TryAdd(rec.Id, rec);
                if (WixXml.Yes(f.A("Assembly")) || f.A("Assembly") is ".net" or "win32")
                {
                    Unmap("Files", $"File '{name}' is installed to the Global Assembly Cache (Assembly='{f.A("Assembly")}').", "Installo installs into the install folder only; ship the assembly next to the application.", f);
                }

                if (folders is null)
                {
                    var key = DisplayDirectory(c.DirectoryId);
                    if (!outside.TryGetValue(key, out var list))
                    {
                        outside[key] = list = [];
                    }

                    list.Add(name);
                }
            }
        }

        foreach (var (folder, names) in outside.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            Unmap("Files", $"{names.Count} file(s) install to {folder}, outside the install folder: {string.Join(", ", names.Take(5))}{(names.Count > 5 ? ", ..." : "")}.",
                "Installo installs files below installDir only. Ship defaults inside installDir and let the application create or copy them on first run, or move installDir to that location.");
        }

        EmitFileSets();
        return _fileSets;
    }

    // Bind paths ($(var.Project.TargetDir)) and bind path variables become a placeholder folder.
    private (string Path, bool Placeholder) ResolveSource(string raw, XElement e)
    {
        var placeholder = false;
        var s = raw.Replace('\\', '/');
        s = Regex.Replace(s, @"\$\(var\.(?<p>[\w.]+?)\.(?<m>TargetDir|OutDir)\)/?", m =>
        {
            placeholder = true;
            BindPath($"var.{m.Groups["p"].Value}.{m.Groups["m"].Value}", $"publish/{m.Groups["p"].Value}/", e);
            return $"publish/{m.Groups["p"].Value}/";
        });
        s = Regex.Replace(s, @"\$\(var\.(?<p>[\w.]+?)\.(?<m>TargetPath|TargetFileName)\)", m =>
        {
            placeholder = true;
            BindPath($"var.{m.Groups["p"].Value}.{m.Groups["m"].Value}", $"publish/{m.Groups["p"].Value}/{m.Groups["p"].Value}.exe", e);
            return $"publish/{m.Groups["p"].Value}/{m.Groups["p"].Value}.exe";
        });
        s = Regex.Replace(s, @"\$\(var\.(?<p>[\w.]+?)\.(?<m>ProjectDir|ProjectPath|SolutionDir)\)/?", m =>
        {
            placeholder = true;
            BindPath($"var.{m.Groups["p"].Value}.{m.Groups["m"].Value}", $"{m.Groups["p"].Value}/", e);
            return $"{m.Groups["p"].Value}/";
        });
        s = Regex.Replace(s, @"!\(bindpath\.(?<n>\w+)\)/?", m =>
        {
            placeholder = true;
            BindPath("bindpath." + m.Groups["n"].Value, m.Groups["n"].Value + "/", e);
            return m.Groups["n"].Value + "/";
        });
        if (s.StartsWith("SourceDir/", StringComparison.OrdinalIgnoreCase))
        {
            s = s["SourceDir/".Length..];
        }

        return (s, placeholder);
    }

    private readonly HashSet<string> _boundVariables = new(StringComparer.Ordinal);

    private void BindPath(string variable, string replacement, XElement e)
    {
        _handledVariables.Add(variable);
        if (_boundVariables.Add(variable))
        {
            Approx("Files", $"The bind path $({variable.Replace("bindpath.", "")}) was mapped to the folder '{replacement}'. Verify it points at your build output.",
                "Edit the 'source' paths in the YAML so they point at your published files.", e);
        }
    }

    private string RebaseSource(string path, string documentDirectory, bool placeholder)
    {
        if (placeholder || options.OutputDirectory is null || path.Contains("$(", StringComparison.Ordinal) || Path.IsPathRooted(path))
        {
            return path;
        }

        var full = Path.GetFullPath(Path.Combine(documentDirectory, path));
        var relative = Path.GetRelativePath(Path.GetFullPath(options.OutputDirectory), full).Replace('\\', '/');
        return path.EndsWith('/') && !relative.EndsWith('/') ? relative + "/" : relative;
    }

    private void AddFilesHarvest(CompInfo c, List<string>? folders)
    {
        var e = c.Element;
        var include = e.A("Include");
        if (include is null)
        {
            Unmap("Files", "A <Files> element without Include was skipped.", null, e);
            return;
        }

        if (folders is null)
        {
            Unmap("Files", $"A <Files> harvest installs to {DisplayDirectory(c.DirectoryId)}, outside the install folder.",
                "Installo installs files below installDir only.", e);
            return;
        }

        var excludes = e.Kids("Exclude").Select(x => (x.A("Files") ?? "").Replace('\\', '/')).Where(x => x.Length > 0).ToList();
        foreach (var raw in include.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var (pattern, placeholder) = ResolveSource(raw, e);
            var folder = Regex.Replace(pattern, @"/\*\*(/\*(\.\*)?)?$", "");
            var target = string.Join('/', folders);
            string source;
            var exclude = new List<string>();
            if (folder != pattern || !pattern.Contains('*'))
            {
                source = RebaseSource(folder, DocOf(e).Directory, placeholder).TrimEnd('/') + "/";
                foreach (var x in excludes)
                {
                    exclude.Add(x.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase) ? x[(folder.Length + 1)..] : x);
                }
            }
            else
            {
                source = RebaseSource(pattern, DocOf(e).Directory, placeholder);
                exclude.AddRange(excludes);
            }

            var set = new FileSet(source, target, exclude, FeatureOf(c));
            _fileSets.Add(set);
            Mapped("Files", $"<Files Include=\"{raw}\"> became the file set '{source}'.", e);
        }
    }

    private sealed record Group(string SourcePrefix, string TargetPrefix, string? Feature, string DocumentDirectory, bool Placeholder);

    private void EmitFileSets()
    {
        var groups = new Dictionary<Group, List<(FileRec File, string Tail)>>();
        var singles = new List<FileRec>();
        foreach (var f in _files.Where(f => f.Rel is not null && f.Component.Included))
        {
            var sourceDir = (Path.GetDirectoryName(f.Source.Replace('/', '\\')) ?? "").Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
            var targetDir = f.DirectorySegments!;
            var k = 0;
            while (k < sourceDir.Count && k < targetDir.Count
                && string.Equals(sourceDir[^(k + 1)], targetDir[^(k + 1)], StringComparison.OrdinalIgnoreCase))
            {
                k++;
            }

            var sourcePrefix = string.Join('/', sourceDir.Take(sourceDir.Count - k));
            var targetPrefix = string.Join('/', targetDir.Take(targetDir.Count - k));
            if (sourcePrefix.Length == 0 || f.Source.Contains('*'))
            {
                singles.Add(f);
                continue;
            }

            var key = new Group(sourcePrefix, targetPrefix, f.Feature, f.DocumentDirectory, f.Placeholder);
            if (!groups.TryGetValue(key, out var list))
            {
                groups[key] = list = [];
            }

            var rest = string.Join('/', sourceDir.Skip(sourceDir.Count - k).Append(f.Name));
            list.Add((f, rest));
        }

        foreach (var (key, members) in groups.OrderBy(g => g.Key.SourcePrefix, StringComparer.Ordinal).ThenBy(g => g.Key.TargetPrefix, StringComparer.Ordinal))
        {
            var folder = Path.GetFullPath(Path.Combine(key.DocumentDirectory, key.SourcePrefix.Replace('/', Path.DirectorySeparatorChar)));
            var sourceText = RebaseSource(key.SourcePrefix + "/", key.DocumentDirectory, key.Placeholder);
            var anchor = members[0].File.Element;
            if (!key.Placeholder && Directory.Exists(folder))
            {
                var included = members.Select(m => m.Tail).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var onDisk = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                    .Select(p => Path.GetRelativePath(folder, p).Replace('\\', '/')).ToList();
                var missing = onDisk.Where(p => !included.Contains(p)).OrderBy(p => p, StringComparer.Ordinal).ToList();
                if (missing.Count == 0)
                {
                    AddSet(sourceText, key, [], $"{members.Count} file(s) of '{sourceText}' collapsed into one folder source (every file of the folder is installed).", anchor, false);
                    continue;
                }

                if (missing.Count <= 10 && members.Count > missing.Count)
                {
                    AddSet(sourceText, key, missing, $"{members.Count} file(s) of '{sourceText}' collapsed into one folder source with {missing.Count} exclude(s).", anchor, false);
                    continue;
                }
            }
            else if (members.Count >= CollapseThreshold)
            {
                AddSet(sourceText, key, [], $"{members.Count} file(s) from '{sourceText}' collapsed into one folder source. The folder could not be read, so check that nothing else lives in it.",
                    anchor, true);
                continue;
            }

            singles.AddRange(members.Select(m => m.File));
        }

        foreach (var f in singles.OrderBy(f => f.Source, StringComparer.Ordinal))
        {
            var targetDir = string.Join('/', f.DirectorySegments!);
            var source = RebaseSource(f.Source, f.DocumentDirectory, f.Placeholder);
            _fileSets.Add(new FileSet(source, targetDir, [], f.Feature));
        }

        if (singles.Count > 0)
        {
            Mapped("Files", $"{singles.Count} file(s) listed one by one as single-file sources.", singles[0].Element);
        }

        var order = _featureElements.Select(f => _featureIds.GetValueOrDefault(f.A("Id") ?? "")).Where(i => i is not null).ToList();
        _fileSets.Sort((a, b) =>
        {
            var c = order.IndexOf(a.Feature).CompareTo(order.IndexOf(b.Feature));
            return c != 0 ? c : string.CompareOrdinal(a.Source, b.Source);
        });
    }

    private void AddSet(string source, Group key, List<string> excludes, string message, XElement anchor, bool unverified)
    {
        var set = new FileSet(source, key.TargetPrefix, excludes, key.Feature);
        _fileSets.Add(set);
        if (unverified)
        {
            _notes.Entry(set, "Collapsed from many WiX components. Check that this folder holds only installed files; add 'exclude:' for the rest.");
            Approx("Files", message, "Add exclude: patterns for files that must not be installed.", anchor);
        }
        else
        {
            Mapped("Files", message, anchor);
        }
    }

    private List<FeatureSpec> BuildFeatures()
    {
        var specs = new List<FeatureSpec>();
        var withComponents = _components.Where(c => c.Included).SelectMany(c => c.Features).ToHashSet(StringComparer.Ordinal);
        foreach (var f in _featureElements)
        {
            var rawId = f.A("Id");
            if (rawId is null || !_featureIds.TryGetValue(rawId, out var id) || !withComponents.Contains(id))
            {
                continue;
            }

            var level = int.TryParse(f.A("Level"), out var l) ? l : 1;
            var required = string.Equals(f.A("Absent"), "disallow", StringComparison.OrdinalIgnoreCase);
            specs.Add(new FeatureSpec(id, f.A("Title") ?? rawId, f.A("Description"), level == 1, required));
            if (f.Parent is { } parent && parent.Is("Feature"))
            {
                Approx("Features", $"Feature '{rawId}' is nested in '{parent.A("Id")}'. Installo features are a flat list.", null, f);
            }
            else
            {
                Mapped("Features", $"Feature '{rawId}' became a feature.", f);
            }
        }

        if (specs.Count <= 1)
        {
            // One feature is the implicit Main feature of Installo: no features section, no feature attributes.
            ClearFeatureAttributes();
            return [new FeatureSpec(FeatureSpec.ImplicitId, FeatureSpec.ImplicitId, null, true, true)];
        }

        return specs;
    }

    private void ClearFeatureAttributes()
    {
        for (var i = 0; i < _fileSets.Count; i++)
        {
            _fileSets[i] = _fileSets[i] with { Feature = null };
        }

        for (var i = 0; i < _registry.Count; i++)
        {
            _registry[i] = _registry[i] with { Feature = null };
        }

        for (var i = 0; i < _firewall.Count; i++)
        {
            _firewall[i] = _firewall[i] with { Feature = null };
        }
    }
}
