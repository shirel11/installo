using System.Buffers.Binary;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>Directories, components and files.</summary>
/// <remarks>
/// Component strategy: one component per file, the file is the KeyPath (Windows Installer component rules: a component
/// has a stable GUID and one key path). The GUID comes from the upgrade code, the platform and the lower-cased target path,
/// so it survives rebuilds and version changes. When the install directory is inside the user profile (per-user packages),
/// the key path is an HKCU registry value instead (ICE38) and every created folder gets a RemoveFile row (ICE64).
/// </remarks>
internal sealed partial class PackagePlanner
{
    private readonly Dictionary<string, FileEntry> _filesByPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DirNode> _dirsByPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _chainDirectoryIds = [];
    private DirNode _root = null!;

    private sealed class DirNode(string relPath, string name, string id)
    {
        public string RelPath { get; } = relPath;
        public string Name { get; } = name;
        public string Id { get; set; } = id;
        public SortedDictionary<string, DirNode> Children { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<FileEntry> Files { get; } = [];
        public IReadOnlyDictionary<string, string> ShortNames { get; set; } = new Dictionary<string, string>();
    }

    private sealed class FileEntry(HarvestedFile source, DirNode directory, string name)
    {
        public HarvestedFile Source { get; } = source;
        public DirNode Directory { get; } = directory;
        public string Name { get; } = name;
        public string Key { get; set; } = "";
        public string ComponentId { get; set; } = "";
    }

    private string UserKey =>
        @"Software\" + Names.EscapeFormatted(Names.SafeFileName(_project.Product.Manufacturer))
        + @"\" + Names.EscapeFormatted(Names.SafeFileName(_project.Product.Name));

    private FileEntry? FindFile(string path) =>
        _filesByPath.TryGetValue(Names.NormalizeRelative(path), out var entry) ? entry : null;

    private void BuildDirectoriesAndFiles(IReadOnlyList<HarvestedFile> files)
    {
        _rows.Add(MsiTables.Directory, "TARGETDIR", null, "SourceDir");
        _rows.Add(MsiTables.Directory, _layout.Root, "TARGETDIR", ".");
        _dirIds.Add(_layout.Root);

        var parent = _layout.Root;
        if (_layout.Segments.Count == 0)
        {
            _rows.Add(MsiTables.Directory, "INSTALLDIR", parent, ".");
            _chainDirectoryIds.Add("INSTALLDIR");
        }

        for (var i = 0; i < _layout.Segments.Count; i++)
        {
            var last = i == _layout.Segments.Count - 1;
            var id = last ? "INSTALLDIR" : Claim(_dirIds, "InstallParent" + (i + 1));
            _rows.Add(MsiTables.Directory, id, parent, new ShortNameGenerator().Add(_layout.Segments[i]));
            _chainDirectoryIds.Add(id);
            parent = id;
        }

        _root = new DirNode("", "", "INSTALLDIR");
        _dirsByPath[""] = _root;
        foreach (var file in files)
        {
            var segments = file.RelPath.Split('\\');
            var node = _root;
            for (var i = 0; i < segments.Length - 1; i++)
            {
                var relPath = string.Join('\\', segments[..(i + 1)]);
                if (!node.Children.TryGetValue(segments[i], out var child))
                {
                    child = new DirNode(relPath, segments[i], "");
                    node.Children[segments[i]] = child;
                    _dirsByPath[relPath] = child;
                }

                node = child;
            }

            var entry = new FileEntry(file, node, segments[^1]);
            node.Files.Add(entry);
            _filesByPath[file.RelPath] = entry;
        }

        AssignDirectories(_root);

        foreach (var file in files)
        {
            AddFile(_filesByPath[file.RelPath]);
        }

        if (_layout.InUserProfile && files.Count > 0)
        {
            AddProfileFolderRemoval();
        }
    }

    /// <summary>Gives every folder below INSTALLDIR an id and a Directory row with short|long names.</summary>
    private void AssignDirectories(DirNode node)
    {
        var names = node.Children.Keys.Concat(node.Files.Select(f => f.Name)).ToList();
        node.ShortNames = names.Count == 0 ? new Dictionary<string, string>() : ShortNameGenerator.AssignAll(names);

        foreach (var child in node.Children.Values)
        {
            child.Id = Claim(_dirIds, "dir_" + child.RelPath.Replace('\\', '_'));
            _rows.Add(MsiTables.Directory, child.Id, node.Id, Fit(node.ShortNames[child.Name], 255, $"The folder name '{child.Name}'"));
            AssignDirectories(child);
        }
    }

    private void AddFile(FileEntry entry)
    {
        CancellationToken.ThrowIfCancellationRequested();
        var source = entry.Source;
        var hint = source.RelPath.Replace('\\', '_');
        entry.Key = Claim(_fileKeys, hint);
        entry.ComponentId = Claim(_componentIds, "c_" + hint);
        var sequence = AllocateSequence(entry.Key);

        string? version = null;
        string? language = null;
        try
        {
            if (!LintOnly)
            {
                (version, language) = FileInfoReader.GetFileVersion(source.SourcePath);
            }
        }
        catch (MsiException ex)
        {
            Report(Severity.Error, BuildCodes.FileUnreadable, $"The version of '{source.SourcePath}' could not be read: {ex.Message}");
        }

        var attributes = Is64Bit ? 256 : 0;
        var keyPath = entry.Key;
        if (_layout.InUserProfile)
        {
            keyPath = AddUserKeyPath(entry.ComponentId);
            attributes |= 4; // msidbComponentAttributesRegistryKeyPath
        }

        _rows.Add(MsiTables.Component, entry.ComponentId, ComponentGuid(_layout.LogicalPath + "\\" + source.RelPath),
            entry.Directory.Id, attributes, null, keyPath);

        var fileName = Fit(entry.Directory.ShortNames[entry.Name], 255, $"The file name '{entry.Name}'");
        _rows.Add(MsiTables.File, entry.Key, entry.ComponentId, fileName, (int)source.Size,
            version, string.IsNullOrEmpty(version) ? null : language, 512 /* vital */, sequence);
        _rows.Add(MsiTables.FeatureComponents, source.Feature, entry.ComponentId);
        _cabinetFiles.Add(new CabEntry(source.SourcePath, entry.Key));

        if (version is null && !LintOnly)
        {
            // Unversioned files are compared by hash, so a file the user modified is not silently replaced.
            var md5 = Digest(source.SourcePath).Md5;
            _rows.Add(MsiTables.MsiFileHash, entry.Key, 0, HashPart(md5, 0), HashPart(md5, 1), HashPart(md5, 2), HashPart(md5, 3));
        }
    }

    private static int HashPart(byte[] md5, int index) => BinaryPrimitives.ReadInt32LittleEndian(md5.AsSpan(index * 4));

    /// <summary>Adds an HKCU value that serves as the key path of a component in the user profile.</summary>
    private string AddUserKeyPath(string componentId)
    {
        var id = Claim(_otherIds, "reg_" + componentId);
        _rows.Add(MsiTables.Registry, id, 1, UserKey, componentId, "#1", componentId);
        return id;
    }

    /// <summary>ICE64: every folder created below the user profile must be listed in RemoveFile so uninstall removes it.</summary>
    private void AddProfileFolderRemoval()
    {
        var firstComponent = FirstComponent(_root)!;
        foreach (var id in _chainDirectoryIds)
        {
            AddRemoveFolder(id, firstComponent);
        }

        void Walk(DirNode node)
        {
            foreach (var child in node.Children.Values)
            {
                AddRemoveFolder(child.Id, FirstComponent(child)!);
                Walk(child);
            }
        }

        Walk(_root);
    }

    private void AddRemoveFolder(string directoryId, string componentId) =>
        _rows.Add(MsiTables.RemoveFile, Claim(_otherIds, "rm_" + directoryId), componentId, null, directoryId, 2);

    private static string? FirstComponent(DirNode node)
    {
        if (node.Files.Count > 0)
        {
            return node.Files[0].ComponentId;
        }

        return node.Children.Values.Select(FirstComponent).FirstOrDefault(c => c is not null);
    }
}
