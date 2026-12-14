using System.Globalization;
using System.Text.RegularExpressions;
using Installo.Core.Model;

namespace Installo.Core.Import.Inno;

// Parameter-style sections: [Components], [Tasks], [Files], [Icons], [Registry], [Run], [UninstallRun] and the ones that cannot be mapped.
internal sealed partial class InnoSession
{
    private static readonly string[] ScriptExtensions = [".ps1", ".exe", ".cmd", ".bat"];

    /// <summary>Splits <c>Name: value; Name2: "a; b"</c> into a case-insensitive dictionary. Quotes around a value are removed.</summary>
    private static Dictionary<string, string> Params(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var parts = new List<string>();
        var sb = new System.Text.StringBuilder();
        var quoted = false;
        foreach (var c in text)
        {
            if (c == '"')
            {
                quoted = !quoted;
            }

            if (c == ';' && !quoted)
            {
                parts.Add(sb.ToString());
                sb.Clear();
            }
            else
            {
                sb.Append(c);
            }
        }

        parts.Add(sb.ToString());
        foreach (var part in parts)
        {
            var m = Regex.Match(part, @"^\s*(?<k>[A-Za-z]+)\s*:\s*(?<v>.*?)\s*$", RegexOptions.Singleline);
            if (!m.Success)
            {
                continue;
            }

            var value = m.Groups["v"].Value;
            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            {
                value = value[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal);
            }

            result[m.Groups["k"].Value] = value;
        }

        return result;
    }

    private static HashSet<string> FlagsOf(Dictionary<string, string> p) =>
        new((p.GetValueOrDefault("Flags") ?? "").Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);

    private void ReadFeatures()
    {
        foreach (var e in Entries("Components"))
        {
            var p = Params(e.Text);
            if (!p.TryGetValue("Name", out var name))
            {
                continue;
            }

            var flags = FlagsOf(p);
            var id = ImportSupport.ToId(name);
            _features.Add(new FeatureSpec(id, p.GetValueOrDefault("Description") ?? name, null, true, flags.Contains("fixed")));
            Approx("Features", $"Component '{name}' became feature '{id}'. Inno component trees and setup types (Types:) are flattened.", "Check 'features' and the feature of each file set.", e.Number);
        }

        foreach (var e in Entries("Tasks"))
        {
            var p = Params(e.Text);
            if (!p.TryGetValue("Name", out var name))
            {
                continue;
            }

            var flags = FlagsOf(p);
            var id = ImportSupport.ToId(name);
            if (_features.Any(f => f.Id == id))
            {
                id += "_task";
            }

            _features.Add(new FeatureSpec(id, p.GetValueOrDefault("Description") ?? name, null, !flags.Contains("unchecked"), false));
            Approx("Features", $"Task '{name}' became feature '{id}' (a checkbox that was a task is now an optional feature).",
                "Shortcuts of a task are always created: Installo shortcuts cannot belong to a feature.", e.Number);
        }
    }

    /// <summary>Feature id of the Components: or Tasks: parameter, or null.</summary>
    private string? FeatureOf(Dictionary<string, string> p, int line, string area)
    {
        foreach (var key in new[] { "Components", "Tasks" })
        {
            if (!p.TryGetValue(key, out var value) || value.Length == 0)
            {
                continue;
            }

            if (Regex.IsMatch(value, @"[!()]|\b(and|or|not)\b", RegexOptions.IgnoreCase))
            {
                Approx(area, $"The {key}: expression '{value}' is a condition; it was not imported.", "Use features and the 'feature:' key.", line);
                continue;
            }

            var names = value.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries);
            var id = ImportSupport.ToId(names[0]);
            var feature = _features.FirstOrDefault(f => f.Id == id || f.Id == id + "_task");
            if (feature is not null)
            {
                if (names.Length > 1)
                {
                    Approx(area, $"{key}: '{value}' lists several names; only '{names[0]}' was kept.", null, line);
                }

                return feature.Id;
            }
        }

        return null;
    }

    private void ReadFiles()
    {
        foreach (var e in Entries("Files"))
        {
            var p = Params(e.Text);
            if (!p.TryGetValue("Source", out var source) || !p.TryGetValue("DestDir", out var destDir))
            {
                Approx("Files", "The line has no Source or no DestDir and was skipped.", null, e.Number);
                continue;
            }

            var flags = FlagsOf(p);
            if (flags.Contains("external") || flags.Contains("dontcopy"))
            {
                Unmap("Files", $"'{source}' is {(flags.Contains("external") ? "an external file taken from the target machine at install time" : "marked dontcopy (extracted by [Code])")}.",
                    "Installo packs build-time files only; ship it as a prerequisite or a script instead.", e.Number);
                continue;
            }

            if (flags.Contains("gacinstall") || flags.Contains("deleteafterinstall"))
            {
                Unmap("Files", $"'{source}' uses the flag {(flags.Contains("gacinstall") ? "gacinstall" : "deleteafterinstall")}, which has no Installo equivalent.", null, e.Number);
                continue;
            }

            if (p.ContainsKey("Check") || p.ContainsKey("BeforeInstall") || p.ContainsKey("AfterInstall"))
            {
                Unmap("Files", $"'{source}' depends on Pascal Script (Check, BeforeInstall or AfterInstall); the condition was dropped.", "Express the condition with features or a launch check.", e.Number);
            }

            var target = InnoConstants.AppRelative(destDir);
            if (target is null)
            {
                Unmap("Files", $"'{source}' is installed to '{destDir}', outside {{app}}. Installo installs below the install folder.",
                    "Use 'registry', 'fonts', 'environment' or a script for files outside the install folder.", e.Number);
                continue;
            }

            if (InnoConstants.Split(source) is { Constant: "src" } srcRoot)
            {
                source = srcRoot.Tail;
            }

            if (InnoConstants.HasConstant(source) || source.StartsWith("compiler:", StringComparison.OrdinalIgnoreCase))
            {
                Unmap("Files", $"Source '{source}' uses a constant or 'compiler:' and was not imported.", "Add a file set for it manually.", e.Number);
                continue;
            }

            if (p.TryGetValue("DestName", out var rename) && rename.Length > 0)
            {
                Approx("Files", $"DestName '{rename}' renames the file; Installo installs files under their source name.", "Rename the file in your build output.", e.Number);
            }

            ExtraFlagNotes(source, flags, e.Number);
            var feature = FeatureOf(p, e.Number, "Files");
            _anyUnfeatured |= feature is null;
            var (set, note) = BuildFileSet(source, target, flags, p.GetValueOrDefault("Excludes"), feature);
            _files.Add(set);
            if (note is not null)
            {
                Approx("Files", note, "Check 'exclude' and the folder.", e.Number);
            }

            Mapped("Files", $"'{source}' to '{(target.Length == 0 ? "{app}" : "{app}\\" + target)}' became files source '{set.Source}'{(set.Target.Length > 0 ? $", target '{set.Target}'" : "")}.", e.Number);
        }
    }

    private void ExtraFlagNotes(string source, HashSet<string> flags, int line)
    {
        if (flags.Contains("regserver") || flags.Contains("regtypelib"))
        {
            Approx("Files", $"'{source}' is registered (regserver or regtypelib); the file is installed but not registered.", "Use the 'com:' section.", line);
        }

        if (flags.Contains("sharedfile") || flags.Contains("uninsneveruninstall") || flags.Contains("onlyifdoesntexist"))
        {
            Approx("Files", $"'{source}' uses a flag for shared, permanent or conditional files (sharedfile, uninsneveruninstall or onlyifdoesntexist); Installo always installs and removes the file.", null, line);
        }

        if (flags.Contains("32bit") || flags.Contains("64bit"))
        {
            Approx("Files", $"'{source}' forces 32-bit or 64-bit handling; Installo uses the platform of the package.", null, line);
        }
    }

    private (FileSet Set, string? Note) BuildFileSet(string source, string target, HashSet<string> flags, string? excludes, string? feature)
    {
        var path = source.Replace('\\', '/');
        var recurse = flags.Contains("recursesubdirs");
        string? note = null;
        var slash = path.LastIndexOf('/');
        var folder = slash < 0 ? "" : path[..(slash + 1)];
        var last = path[(slash + 1)..];
        string result;
        if (last == "*" && recurse)
        {
            result = ImportSupport.Rebase(folder.Length == 0 ? "./" : folder, _dir, options.OutputDirectory);
        }
        else if (last.Contains('*') || last.Contains('?'))
        {
            var rebasedFolder = ImportSupport.Rebase(folder.Length == 0 ? "./" : folder, _dir, options.OutputDirectory);
            result = rebasedFolder + (recurse ? "**/" : "") + last;
        }
        else
        {
            result = ImportSupport.Rebase(path, _dir, options.OutputDirectory);
        }

        if (Path.IsPathRooted(source))
        {
            note = $"Source '{source}' is an absolute path; make it relative to your project.";
        }

        var exclude = new List<string>();
        if (!string.IsNullOrWhiteSpace(excludes))
        {
            foreach (var pattern in excludes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var g = pattern.Replace('\\', '/');
                exclude.Add(g.Contains('/') ? g : "**/" + g);
            }

            note = (note is null ? "" : note + " ") + $"Excludes '{excludes}' became exclude globs; check that they match what Inno left out.";
        }

        return (new FileSet(result, target.Replace('\\', '/'), exclude, feature), note);
    }

    private void ReadIcons()
    {
        foreach (var e in Entries("Icons"))
        {
            var p = Params(e.Text);
            if (!p.TryGetValue("Name", out var name) || !p.TryGetValue("Filename", out var filename))
            {
                continue;
            }

            if (filename.Equals("{uninstallexe}", StringComparison.OrdinalIgnoreCase))
            {
                Mapped("Shortcuts", $"The uninstall shortcut '{name}' was left out: Add or remove programs already offers uninstall.", e.Number);
                continue;
            }

            var folder = InnoConstants.ShortcutFolder(name);
            if (folder is null)
            {
                Unmap("Shortcuts", $"Shortcut '{name}' is not in {{group}} or a desktop or startup folder.", "Installo shortcuts go to the start menu, desktop or startup folder.", e.Number);
                continue;
            }

            var target = InnoConstants.AppRelative(filename);
            if (target is null || target.Length == 0)
            {
                Unmap("Shortcuts", $"Shortcut '{name}' points to '{filename}', which is not an installed file below {{app}}.", "A shortcut target must be an installed file.", e.Number);
                continue;
            }

            var parts = folder.Value.Tail.Split('\\', StringSplitOptions.RemoveEmptyEntries);
            var displayName = parts.Length > 0 ? parts[^1] : _appName;
            if (parts.Length > 1)
            {
                Approx("Shortcuts", $"Shortcut '{name}' sits in a start menu subfolder; Installo puts it directly in its own start menu folder.", null, e.Number);
            }

            if (InnoConstants.HasConstant(displayName))
            {
                Approx("Shortcuts", $"The shortcut name '{displayName}' contains a constant or {{cm:...}} message; it was written as is.", "Set a plain name.", e.Number);
            }

            if (p.ContainsKey("Tasks") || p.ContainsKey("Components"))
            {
                Approx("Shortcuts", $"Shortcut '{displayName}' is conditional (Tasks or Components); it is now always created.", "Installo shortcuts cannot belong to a feature; remove it if the task was optional.", e.Number);
            }

            string? work = p.GetValueOrDefault("WorkingDir");
            if (work is not null && InnoConstants.AppRelative(work) is not ("" or null))
            {
                Approx("Shortcuts", $"WorkingDir '{work}' was not imported.", null, e.Number);
            }

            var icon = p.GetValueOrDefault("IconFilename") is { } i ? InnoConstants.AppRelative(i) : null;
            var args = p.GetValueOrDefault("Parameters");
            _shortcuts.Add(new ShortcutSpec(displayName, target, folder.Value.Location,
                args is null ? null : InnoConstants.ReplaceApp(args), p.GetValueOrDefault("Comment"), icon is { Length: > 0 } ? icon : null));
            Mapped("Shortcuts", $"Shortcut '{displayName}' ({folder.Value.Location}) to '{target}'.", e.Number);
        }
    }

    private void ReadRegistry()
    {
        foreach (var e in Entries("Registry"))
        {
            var p = Params(e.Text);
            if (!p.TryGetValue("Root", out var rootText) || !p.TryGetValue("Subkey", out var key))
            {
                continue;
            }

            var root = rootText.ToUpperInvariant() switch
            {
                "HKLM" => RegistryRoot.Hklm,
                "HKCU" => RegistryRoot.Hkcu,
                "HKCR" => RegistryRoot.Hkcr,
                "HKU" => RegistryRoot.Hku,
                "HKA" => RegistryRoot.Hkmu,
                _ => (RegistryRoot?)null,
            };
            if (root is null)
            {
                Unmap("Registry", $"The root '{rootText}' is not supported.", null, e.Number);
                continue;
            }

            var type = (p.GetValueOrDefault("ValueType") ?? "none").ToLowerInvariant();
            if (type == "none")
            {
                Unmap("Registry", $"'{key}' only creates or deletes a key (ValueType none).", "Installo writes registry values; add a value to the key.", e.Number);
                continue;
            }

            var data = p.GetValueOrDefault("ValueData") ?? "";
            var (spec, problem) = RegistryValue(root.Value, key, p.GetValueOrDefault("ValueName"), type, data, FeatureOf(p, e.Number, "Registry"));
            if (spec is null)
            {
                Unmap("Registry", $"'{key}' value '{p.GetValueOrDefault("ValueName")}': {problem}", null, e.Number);
                continue;
            }

            _anyUnfeatured |= spec.Feature is null;
            _registry.Add(spec);
            var flags = FlagsOf(p);
            if (flags.Overlaps(["createvalueifdoesntexist", "dontcreatekey", "preservestringtype", "deletekey", "deletevalue", "noerror"]))
            {
                Approx("Registry", $"'{key}': the flags '{p.GetValueOrDefault("Flags")}' change when Inno writes or deletes the value; Installo always writes it and removes it on uninstall.", null, e.Number);
            }
            else if (data.Contains("{app}", StringComparison.OrdinalIgnoreCase))
            {
                Approx("Registry", $"'{key}': {{app}} became [INSTALLDIR], which ends with a backslash.", null, e.Number);
            }
            else if (InnoConstants.HasConstant(data) || InnoConstants.HasConstant(key))
            {
                Approx("Registry", $"'{key}': a constant in the key or data was left as written.", "Replace it with the right [Property].", e.Number);
            }
            else
            {
                Mapped("Registry", $"{rootText}\\{key} value '{p.GetValueOrDefault("ValueName") ?? "(default)"}' ({type}).", e.Number);
            }
        }
    }

    private static (RegistrySpec? Spec, string? Problem) RegistryValue(RegistryRoot root, string key, string? name, string type, string data, string? feature)
    {
        var valueName = string.IsNullOrEmpty(name) ? null : name;
        var text = InnoConstants.ReplaceApp(data);
        switch (type)
        {
            case "string":
                return (new RegistrySpec(root, key, valueName, text, RegistryValueType.String, feature), null);
            case "expandsz":
                return (new RegistrySpec(root, key, valueName, text, RegistryValueType.ExpandString, feature), null);
            case "multisz":
                return (new RegistrySpec(root, key, valueName, text.Replace("<br>", "\n", StringComparison.OrdinalIgnoreCase), RegistryValueType.MultiString, feature), null);
            case "dword" or "qword":
                var digits = data.Trim();
                var ok = digits.StartsWith('$')
                    ? ulong.TryParse(digits[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var n)
                    : ulong.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out n);
                if (!ok || (type == "dword" && n > uint.MaxValue))
                {
                    return (null, $"the {type} data '{data}' is not a number.");
                }

                return (new RegistrySpec(root, key, valueName, n.ToString(CultureInfo.InvariantCulture), type == "dword" ? RegistryValueType.Dword : RegistryValueType.Qword, feature), null);
            case "binary":
                var hex = Regex.Replace(data, @"\s+", "");
                return Regex.IsMatch(hex, "^([0-9A-Fa-f]{2})+$")
                    ? (new RegistrySpec(root, key, valueName, hex, RegistryValueType.Binary, feature), null)
                    : (null, "the binary data is not a list of hex bytes.");
            default:
                return (null, $"the value type '{type}' is not supported.");
        }
    }

    private void ReadRun(string section, ScriptPhase phase)
    {
        foreach (var e in Entries(section))
        {
            var p = Params(e.Text);
            if (!p.TryGetValue("Filename", out var filename))
            {
                continue;
            }

            var flags = FlagsOf(p);
            var rel = InnoConstants.AppRelative(filename);
            var ext = rel is null ? "" : Path.GetExtension(rel);
            if (flags.Contains("postinstall") && section == "Run")
            {
                if (_launch is null && rel is { Length: > 0 } && ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) && !flags.Contains("shellexec") && !p.ContainsKey("Parameters"))
                {
                    _launch = rel;
                    Mapped("Run", $"The postinstall entry '{rel}' became ui.launchAfterInstall.", e.Number);
                }
                else
                {
                    Unmap("Run", $"The postinstall entry '{filename}' cannot be mapped (Installo offers one 'Launch now' for an installed .exe without arguments).",
                        "Use 'scripts:' if it must always run, or fileAssociations for documents.", e.Number);
                }

                continue;
            }

            if (rel is null || rel.Length == 0 || !ScriptExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
            {
                Unmap(section, $"'{filename}' cannot become a script: 'scripts:' runs installed {string.Join(", ", ScriptExtensions)} files below the install folder.",
                    "Install the file with 'files:' and run it from 'scripts:'.", e.Number);
                continue;
            }

            var args = p.GetValueOrDefault("Parameters");
            var spec = new ScriptSpec(rel.Replace('/', '\\'), args is null ? null : InnoConstants.ReplaceApp(args), false, flags.Contains("runasoriginaluser"), false, null, FeatureOf(p, e.Number, section))
            {
                When = [phase],
            };
            _scripts.Add(spec);
            var notes = new List<string>();
            if (p.ContainsKey("Check"))
            {
                notes.Add("its Check: condition (Pascal Script) was dropped");
            }

            if (flags.Contains("nowait"))
            {
                notes.Add("nowait is ignored (Installo waits for the process)");
            }

            if (flags.Contains("shellexec"))
            {
                notes.Add("shellexec is ignored");
            }

            Approx(section, $"'{rel}' became a script that runs {(phase == ScriptPhase.Install ? "at install" : "at uninstall")} as a deferred custom action" + (notes.Count == 0 ? "." : $"; {string.Join("; ", notes)}."),
                "Check the order and the account (scripts run as LocalSystem), and add 'condition:' if it was conditional.", e.Number);
        }
    }

    private void ReadOtherSections()
    {
        foreach (var (name, why) in new (string, string)[]
        {
            ("Dirs", "Installo creates folders only for installed files; empty folders are not created."),
            ("InstallDelete", "Files removed before install are not supported."),
            ("UninstallDelete", "Windows Installer removes only what it installed; extra cleanup needs an uninstall script."),
            ("INI", "Use the 'iniFiles:' section."),
            ("Languages", "The Installo installer UI is not translated by the import."),
            ("Messages", "Text overrides are not imported."),
            ("CustomMessages", "Text overrides are not imported."),
            ("LangOptions", "Language options are not imported."),
            ("ISSigKeys", "Signing keys are not imported; use the 'signing:' section."),
        })
        {
            var entries = Entries(name).ToList();
            if (entries.Count == 0)
            {
                continue;
            }

            var suggestion = name switch
            {
                "UninstallDelete" => "Add an uninstall script ('scripts:' with when: uninstall) that removes the extra files.",
                "INI" => "Use the 'iniFiles:' section.",
                _ => null,
            };
            Unmap("Other sections", $"[{name}] with {entries.Count} line(s) was not imported. {why}", suggestion, entries[0].Number);
        }

        foreach (var types in Entries("Types").Take(1))
        {
            Mapped("Features", "[Types] (setup types) are ignored: Installo features have no types.", types.Number);
        }

        var known = new HashSet<string>(["Setup", "Files", "Icons", "Registry", "Run", "UninstallRun", "Components", "Tasks", "Types", "Code", "Dirs", "InstallDelete", "UninstallDelete",
            "INI", "Languages", "Messages", "CustomMessages", "LangOptions", "ISSigKeys"], StringComparer.OrdinalIgnoreCase);
        foreach (var (name, lines) in _sections.Where(s => !known.Contains(s.Key)))
        {
            Unmap("Other sections", $"The section [{name}] is not known to the importer and was skipped.", null, lines.FirstOrDefault()?.Number ?? 1);
        }
    }

    private void ReadCode()
    {
        if (!_sections.TryGetValue("Code", out var lines) || lines.Count == 0)
        {
            return;
        }

        var text = string.Join('\n', lines.Skip(1).Select(l => l.Text));
        var functions = Regex.Matches(text, @"^\s*(?:function|procedure)\s+(\w+)", RegexOptions.IgnoreCase | RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var count = lines.Skip(1).Count(l => l.Text.Trim().Length > 0);
        Unmap("Pascal Script", $"[Code] ({count} line(s){(functions.Count == 0 ? "" : ", routines: " + string.Join(", ", functions.Take(12)))}) cannot be converted.",
            "Rebuild the logic with 'prerequisites:', 'scripts:', 'pages:' and 'configEdits:'. Entries that used Check:, BeforeInstall: or AfterInstall: lost those conditions.", lines[0].Number);
    }

    private List<FeatureSpec> BuildFeatures()
    {
        if (_features.Count == 0)
        {
            return [new FeatureSpec(FeatureSpec.ImplicitId, FeatureSpec.ImplicitId, null, true, true)];
        }

        var list = new List<FeatureSpec>(_features);
        if (_anyUnfeatured)
        {
            var id = _features.Any(f => f.Id.Equals(FeatureSpec.ImplicitId, StringComparison.OrdinalIgnoreCase)) ? "Core" : FeatureSpec.ImplicitId;
            list.Insert(0, new FeatureSpec(id, id, null, true, true));
        }

        return list;
    }
}
