using Installo.Core.Build.CustomActions;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>Fonts (<c>fonts:</c> in the YAML file).</summary>
/// <remarks>
/// Per-machine package: each font is a file in <c>FontsFolder</c> with a row in the standard Font table; the RegisterFonts and UnregisterFonts
/// standard actions write and remove the machine registration (HKLM). The title is read from the font file by Windows Installer for a
/// .ttf, so FontTitle stays empty unless the YAML sets one; for .otf and .ttc the title is read from the name table here and passed along.
/// Per-user package: the Font table cannot be used (it registers under HKLM and writes to the system folder). Instead the file goes to
/// <c>%LOCALAPPDATA%\Microsoft\Windows\Fonts</c> and an HKCU value <c>Software\Microsoft\Windows NT\CurrentVersion\Fonts\&lt;title&gt; (TrueType|OpenType)</c>
/// points to it, which is what Windows 10 1809 and later do for "install for me". The registry value is the component key path (ICE38).
/// Dual-purpose packages are refused, because the registration differs per scope.
/// </remarks>
internal sealed partial class PackagePlanner
{
    private const string UserFontsRegistryKey = @"Software\Microsoft\Windows NT\CurrentVersion\Fonts";
    private static readonly string[] FontExtensions = [".ttf", ".otf", ".ttc"];

    private sealed record ResolvedFont(string Path, string FileName, string? Title, string Feature);

    private void BuildFonts()
    {
        if (_project.Fonts.Count == 0)
        {
            return;
        }

        if (_project.Scope == InstallScope.Dual)
        {
            Report(Severity.Error, FontCertificateCodes.FontScopeNotSupported,
                "Fonts cannot be installed by a dual-purpose package: a per-machine install registers them in the Windows fonts folder (HKLM) and a per-user install in the user's font folder (HKCU). Set 'scope' to perMachine or perUser.");
            return;
        }

        var fonts = ResolveFonts();
        if (HasErrors || fonts.Count == 0)
        {
            return;
        }

        var perUser = _project.Scope == InstallScope.PerUser;
        var userFolder = perUser ? EnsureUserFontsFolder() : EnsureStandardFolder("FontsFolder");
        string? firstComponent = null;
        foreach (var font in fonts)
        {
            var info = FontFile.Read(font.Path, out var problem);
            if (info is null)
            {
                Report(Severity.Error, FontCertificateCodes.FontFileProblem, $"The font '{font.FileName}' cannot be used: {problem}");
                continue;
            }

            var title = font.Title ?? info.Title;
            var key = Claim(_fileKeys, "font_" + font.FileName);
            var componentId = Claim(_componentIds, "c_font_" + font.FileName);
            firstComponent ??= componentId;
            var shortName = new ShortNameGenerator().Add(font.FileName);
            string keyPath = key;
            var attributes = ComponentAttributes(perUser);
            string? registryId = null;
            if (perUser)
            {
                registryId = Claim(_otherIds, "reg_" + componentId);
                keyPath = registryId;
            }

            _rows.Add(MsiTables.Component, componentId, ComponentGuid("font|" + (perUser ? "user|" : "machine|") + font.FileName), userFolder, attributes, null, keyPath);
            var size = new FileInfo(font.Path).Length;
            _rows.Add(MsiTables.File, key, componentId, Fit(shortName, 255, $"The font file name '{font.FileName}'"), (int)size, null, null, 0, _cabinetFiles.Count + 1);
            _rows.Add(MsiTables.FeatureComponents, font.Feature, componentId);
            _cabinetFiles.Add(new CabEntry(font.Path, key));
            AddFontHash(font.Path, key);

            if (perUser)
            {
                var name = Names.EscapeFormatted((info with { Title = title }).RegistryName);
                _rows.Add(MsiTables.Registry, registryId, 1, UserFontsRegistryKey, name, $"[#{key}]", componentId);
            }
            else
            {
                // A .ttf is titled by Windows Installer itself; .otf and .ttc get the title from the name table (or the YAML).
                var explicitTitle = font.Title ?? (Path.GetExtension(font.FileName).Equals(".ttf", StringComparison.OrdinalIgnoreCase) ? null : title);
                _rows.Add(MsiTables.Font, key, explicitTitle is null ? null : Fit(explicitTitle, 128, $"The title of font '{font.FileName}'"));
            }

            _hashedFiles.Add(font.Path);
        }

        if (perUser && firstComponent is not null)
        {
            // ICE64: every folder this package creates below the user profile is removed again when it is empty.
            foreach (var id in _userFontFolderIds)
            {
                AddRemoveFolder(id, firstComponent);
            }
        }
    }

    private readonly List<string> _userFontFolderIds = [];

    /// <summary>Directory rows for <c>LocalAppDataFolder\Microsoft\Windows\Fonts</c>; returns the id of the last one.</summary>
    private string EnsureUserFontsFolder()
    {
        var parent = EnsureStandardFolder("LocalAppDataFolder");
        foreach (var segment in new[] { "Microsoft", "Windows", "Fonts" })
        {
            var id = Claim(_dirIds, "dir_userfonts_" + segment);
            _rows.Add(MsiTables.Directory, id, parent, new ShortNameGenerator().Add(segment));
            _userFontFolderIds.Add(id);
            parent = id;
        }

        return parent;
    }

    private void AddFontHash(string path, string key)
    {
        try
        {
            var (h1, h2, h3, h4) = FileInfoReader.GetFileHash(path);
            _rows.Add(MsiTables.MsiFileHash, key, 0, h1, h2, h3, h4);
        }
        catch (MsiException ex)
        {
            Report(Severity.Error, BuildCodes.FileUnreadable, $"The hash of '{path}' could not be computed: {ex.Message}");
        }
    }

    private List<ResolvedFont> ResolveFonts()
    {
        var result = new List<ResolvedFont>();
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var font in _project.Fonts)
        {
            var feature = ResolveFeature(font.Feature, $"The font '{font.File}'");
            if (feature is null)
            {
                continue;
            }

            var text = font.File.Trim().Replace('/', '\\');
            var full = Path.GetFullPath(Path.IsPathRooted(text) ? text : Path.Combine(_project.ProjectDirectory, text));
            IEnumerable<string> paths;
            if (text.IndexOfAny(['*', '?']) >= 0)
            {
                var directory = Path.GetDirectoryName(full)!;
                if (directory.IndexOfAny(['*', '?']) >= 0 || !Directory.Exists(directory))
                {
                    Report(Severity.Error, FontCertificateCodes.FontFileProblem,
                        $"The font pattern '{font.File}' needs an existing folder without wildcards (only the file name may have '*' or '?'). Looked for '{directory}'.");
                    continue;
                }

                paths = Directory.EnumerateFiles(directory, Path.GetFileName(full)).Where(p => FontExtensions.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase))
                    .Order(StringComparer.OrdinalIgnoreCase).ToList();
                if (!paths.Any())
                {
                    Report(Severity.Error, FontCertificateCodes.FontFileProblem, $"The font pattern '{font.File}' matched no .ttf, .otf or .ttc files (looked in '{directory}').");
                    continue;
                }
            }
            else if (File.Exists(full))
            {
                paths = [full];
            }
            else
            {
                Report(Severity.Error, FontCertificateCodes.FontFileProblem, $"The font file '{font.File}' was not found (looked for '{full}'). Paths are relative to the YAML file.");
                continue;
            }

            foreach (var path in paths)
            {
                var fileName = Path.GetFileName(path);
                if (names.TryGetValue(fileName, out var other))
                {
                    if (!string.Equals(other, path, StringComparison.OrdinalIgnoreCase))
                    {
                        Report(Severity.Error, FontCertificateCodes.FontDuplicate, $"Two fonts would be installed as '{fileName}': '{other}' and '{path}'.");
                    }

                    continue;
                }

                names[fileName] = path;
                result.Add(new ResolvedFont(path, fileName, font.Title, feature));
            }
        }

        return result;
    }
}
