using System.Text;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi.Schema;
using Installo.Core.Parsing;

namespace Installo.Core.Build;

/// <summary>
/// Shell integration: file associations, URL protocol handlers and classic context menu entries.
/// <para>
/// Why plain Registry rows and not the Extension, ProgId, Verb and MIME tables: those tables register the association as
/// advertised (the shortcut-like "install on first use" behaviour, COM-style class registration) and are tied to the
/// per-machine HKCR view, which cannot target the per-user hive. Registry rows under <c>Software\Classes</c> work the same
/// way for per-user (HKCU), per-machine (HKLM) and dual-purpose (HKMU) packages, are removed again on uninstall, and the open
/// command is <c>[INSTALLDIR]relative\path</c>, so it always points to the installed program.
/// </para>
/// <para>
/// Windows 10 and later own the default app choice (the UserChoice key, protected by a hash). The package therefore never
/// writes it: a ProgId is registered under <c>.ext\OpenWithProgids</c> (an "Open with" candidate) and in a
/// <c>Capabilities</c> key published through <c>RegisteredApplications</c> (shows up in Settings, Default apps). The extension's
/// own default value is only written when the project asks for <c>setAsDefault</c>.
/// </para>
/// </summary>
internal sealed partial class PackagePlanner
{
    private const string ClassesKey = @"Software\Classes\";

    /// <summary>Registry rows of one shell entry; they all share one component.</summary>
    private sealed class ShellRows(string name, string feature)
    {
        public string Name { get; } = name;
        public string Feature { get; } = feature;
        public List<(string Key, string? ValueName, string? Value)> Items { get; } = [];

        public void Add(string key, string? valueName, string? value) => Items.Add((key, valueName, value));
    }

    private HashSet<string> _shellValues = new(StringComparer.OrdinalIgnoreCase);

    private int ShellRoot => _project.Scope switch
    {
        InstallScope.PerUser => 1,
        InstallScope.PerMachine => 2,
        _ => -1,
    };

    private void BuildShell()
    {
        if (_project.FileAssociations.Count == 0 && _project.Protocols.Count == 0 && _project.ContextMenu.Count == 0)
        {
            return;
        }

        _shellValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var capabilityFiles = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var capabilityUrls = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<ShellRows>();

        foreach (var association in _project.FileAssociations)
        {
            if (BuildAssociation(association, capabilityFiles) is { } rows)
            {
                entries.Add(rows);
            }
        }

        foreach (var protocol in _project.Protocols)
        {
            if (BuildProtocol(protocol, capabilityUrls) is { } rows)
            {
                entries.Add(rows);
            }
        }

        foreach (var menu in _project.ContextMenu)
        {
            if (BuildContextMenuEntry(menu) is { } rows)
            {
                entries.Add(rows);
            }
        }

        if (capabilityFiles.Count + capabilityUrls.Count > 0)
        {
            entries.Add(BuildCapabilities(capabilityFiles, capabilityUrls));
        }

        foreach (var rows in entries)
        {
            EmitShellComponent(rows);
        }
    }

    private ShellRows? BuildAssociation(FileAssociationSpec spec, SortedDictionary<string, string> capabilityFiles)
    {
        if (!ResolveShellProgram(spec.Program, spec.Icon, "file association for " + string.Join(", ", spec.Extensions), out var program, out var icon))
        {
            return null;
        }

        var progId = spec.ProgId ?? DefaultProgId(spec.Extensions.FirstOrDefault() ?? ".file");
        if (progId.Length > 39 || progId.Length == 0 || !char.IsAsciiLetter(progId[0]))
        {
            Report(Severity.Error, ShellBuildCodes.InvalidShellValue,
                $"The ProgId '{progId}' is not valid (1 to 39 characters, starting with a letter). Set 'progId' explicitly.");
            return null;
        }

        var rows = new ShellRows("assoc_" + progId, spec.Feature ?? program.Source.Feature);
        var key = ClassesKey + progId;
        if (!ClaimShell(key, null))
        {
            return null;
        }

        rows.Add(key, null, ShellText(spec.Description));
        rows.Add(key + @"\DefaultIcon", null, IconValue(icon, spec.IconIndex));
        rows.Add(key + @"\shell\open\command", null, CommandValue(program, spec.Arguments ?? "\"%1\""));
        foreach (var verb in spec.Verbs ?? [])
        {
            var verbKey = $@"{key}\shell\{verb.Name}";
            if (!ClaimShell(verbKey, null))
            {
                continue;
            }

            rows.Add(verbKey, null, ShellText(verb.Label ?? verb.Name));
            rows.Add(verbKey + @"\command", null, CommandValue(program, verb.Arguments ?? "\"%1\""));
        }

        foreach (var extension in spec.Extensions)
        {
            if (!ClaimShell(ClassesKey + extension + @"\OpenWithProgids", progId))
            {
                continue;
            }

            // "Open with" candidate; the value data is ignored by Windows, only the value name (the ProgId) counts.
            rows.Add(ClassesKey + extension + @"\OpenWithProgids", progId, null);
            if (spec.ContentType is not null)
            {
                rows.Add(ClassesKey + extension, "Content Type", ShellText(spec.ContentType));
            }

            if (spec.SetAsDefault)
            {
                rows.Add(ClassesKey + extension, null, progId);
            }

            capabilityFiles[extension] = progId;
        }

        return rows;
    }

    private ShellRows? BuildProtocol(ProtocolSpec spec, SortedDictionary<string, string> capabilityUrls)
    {
        if (!ResolveShellProgram(spec.Program, spec.Icon, $"URL protocol '{spec.Scheme}'", out var program, out var icon))
        {
            return null;
        }

        var key = ClassesKey + spec.Scheme;
        if (!ClaimShell(key, null))
        {
            return null;
        }

        var rows = new ShellRows("proto_" + spec.Scheme, spec.Feature ?? program.Source.Feature);
        rows.Add(key, null, ShellText(spec.Description ?? $"URL:{spec.Scheme} Protocol"));
        rows.Add(key, "URL Protocol", null);
        rows.Add(key + @"\DefaultIcon", null, IconValue(icon, spec.IconIndex));
        rows.Add(key + @"\shell\open\command", null, CommandValue(program, spec.Arguments ?? "\"%1\""));
        capabilityUrls[spec.Scheme] = spec.Scheme;
        return rows;
    }

    private ShellRows? BuildContextMenuEntry(ContextMenuSpec spec)
    {
        if (!ResolveShellProgram(spec.Program, spec.Icon, $"context menu entry '{spec.Name}'", out var program, out var icon))
        {
            return null;
        }

        var id = spec.Id ?? ProjectParser.DeriveMenuId(spec.Name);
        var places = new List<(string Key, string DefaultArguments)>();
        foreach (var target in spec.On ?? [])
        {
            places.Add(target switch
            {
                ContextMenuTarget.AllFiles => (ClassesKey + @"*\shell\" + id, "\"%1\""),
                ContextMenuTarget.Folders => (ClassesKey + @"Directory\shell\" + id, "\"%1\""),
                _ => (ClassesKey + @"Directory\Background\shell\" + id, "\"%V\""),
            });
        }

        foreach (var extension in spec.Extensions ?? [])
        {
            // SystemFileAssociations applies to the extension whatever ProgId owns it, so no one's default app is changed.
            places.Add((ClassesKey + @"SystemFileAssociations\" + extension + @"\shell\" + id, "\"%1\""));
        }

        var rows = new ShellRows("menu_" + id, spec.Feature ?? program.Source.Feature);
        foreach (var (key, defaultArguments) in places)
        {
            if (!ClaimShell(key, null))
            {
                continue;
            }

            rows.Add(key, null, ShellText(spec.Name));
            if (spec.Icon is not null)
            {
                rows.Add(key, "Icon", IconValue(icon, spec.IconIndex));
            }

            rows.Add(key + @"\command", null, CommandValue(program, spec.Arguments ?? defaultArguments));
        }

        return rows.Items.Count == 0 ? null : rows;
    }

    private ShellRows BuildCapabilities(SortedDictionary<string, string> files, SortedDictionary<string, string> urls)
    {
        // One Capabilities key for the product. Owned by the first feature: the entries it lists are registered by their own components.
        var capabilities = UserKey + @"\Capabilities";
        var rows = new ShellRows("capabilities", _features[0].Id);
        rows.Add(capabilities, "ApplicationName", ShellText(_project.Product.Name));
        rows.Add(capabilities, "ApplicationDescription", ShellText(_project.Product.Description ?? _project.Product.Name));
        foreach (var (extension, progId) in files)
        {
            rows.Add(capabilities + @"\FileAssociations", extension, progId);
        }

        foreach (var (scheme, progId) in urls)
        {
            rows.Add(capabilities + @"\URLAssociations", scheme, progId);
        }

        rows.Add(@"Software\RegisteredApplications", ShellText(_project.Product.Name), capabilities);
        return rows;
    }

    private void EmitShellComponent(ShellRows rows)
    {
        var componentId = Claim(_componentIds, "c_shell_" + rows.Name);
        var ids = new List<string>();
        foreach (var (key, valueName, value) in rows.Items)
        {
            var name = valueName ?? (value is null ? "+" : "@");
            ids.Add(Claim(_otherIds, $"reg_shell_{rows.Name}_{ids.Count}"));
            _rows.Add(MsiTables.Registry, ids[^1], ShellRoot, key, name, value, componentId);
        }

        _rows.Add(MsiTables.Component, componentId, ComponentGuid("shell|" + rows.Name), "INSTALLDIR", ComponentAttributes(true), null, ids[0]);
        _rows.Add(MsiTables.FeatureComponents, rows.Feature, componentId);
    }

    private bool ResolveShellProgram(string programPath, string? iconPath, string what, out FileEntry program, out FileEntry icon)
    {
        icon = null!;
        program = FindFile(programPath)!;
        if (program is null)
        {
            Report(Severity.Error, ShellBuildCodes.ProgramNotInstalled,
                $"The {what} runs '{programPath}', which is not among the installed files. Use the path relative to the install folder, for example bin\\App.exe.");
            return false;
        }

        icon = program;
        if (iconPath is not null)
        {
            var found = FindFile(iconPath);
            if (found is null)
            {
                Report(Severity.Error, ShellBuildCodes.IconNotInstalled,
                    $"The icon '{iconPath}' of the {what} is not among the installed files. The icon must be an installed .exe, .dll or .ico, given relative to the install folder.");
                return false;
            }

            icon = found;
        }

        return true;
    }

    /// <summary>Claims a (key, value name) pair; reports a duplicate when two entries write the same value.</summary>
    private bool ClaimShell(string key, string? valueName)
    {
        if (key.Length > 255)
        {
            Report(Severity.Error, ShellBuildCodes.InvalidShellValue, $"The registry key '{key}' is longer than 255 characters.");
            return false;
        }

        if (!_shellValues.Add($"{key}|{valueName}"))
        {
            Report(Severity.Error, ShellBuildCodes.DuplicateShellRegistry,
                $"Two shell entries write the same registry key '{key}'. Use a different progId, scheme or id.");
            return false;
        }

        return true;
    }

    private string DefaultProgId(string extension)
    {
        var sb = new StringBuilder();
        foreach (var c in _project.Product.Name.Where(char.IsAsciiLetterOrDigit))
        {
            sb.Append(c);
        }

        if (sb.Length == 0 || !char.IsAsciiLetter(sb[0]))
        {
            sb.Insert(0, "App");
        }

        var suffix = new string(extension.Where(char.IsAsciiLetterOrDigit).ToArray());
        return sb.Append('.').Append(suffix.Length == 0 ? "file" : suffix).ToString();
    }

    /// <summary>Literal text for a Registry value: brackets escaped, and a leading '#' doubled (it would mean DWORD).</summary>
    private static string ShellText(string text)
    {
        var escaped = Names.EscapeFormatted(text);
        return escaped.StartsWith('#') ? "#" + escaped : escaped;
    }

    // The path is [INSTALLDIR]relative\path, not [#fileKey]: a [#key] in a registry row that belongs to another component than the
    // file raises ICE69, and the shell entries must stay independent of the component layout of the files.
    private static string InstalledPath(FileEntry file) => "[INSTALLDIR]" + Names.EscapeFormatted(file.Source.RelPath);

    private static string CommandValue(FileEntry program, string arguments) => $"\"{InstalledPath(program)}\" {arguments}";

    private static string IconValue(FileEntry icon, int index) => $"\"{InstalledPath(icon)}\",{index}";
}
