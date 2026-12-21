using System.Globalization;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Transforms;

// Declarative table edits of a transform: registry values, shortcuts and files.
public static partial class TransformBuilder
{
    private const int ComponentRegistryKeyPath = 4, Component64Bit = 256;

    private static readonly Guid TransformNamespace = Guid.Parse("4B7C1E52-93D0-4F6A-8E21-5D0C7A9B3F14");

    private static void ApplyTableEdits(TransformRequest request, MsiDatabase reference, MsiDatabase edit, List<Diagnostic> found)
    {
        var registry = reference.ReadRows("Registry", "Registry", "Root", "Key", "Name", "Component_");
        var removed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in request.RemoveRegistry)
        {
            var matches = registry.Where(r => Matches(r, value)).ToList();
            if (matches.Count == 0)
            {
                found.Add(Error(TransformCodes.RegistryValueNotFound, $"The registry value {Describe(value)} is not in the MSI, so it cannot be removed."));
                continue;
            }

            foreach (var row in matches)
            {
                edit.Execute("DELETE FROM `Registry` WHERE `Registry` = ?", row[0]);
                removed.Add(row[0]!);
            }
        }

        // A component whose key path was a removed value gets another value of its own, or its folder (listed in CreateFolder).
        foreach (var owner in reference.ReadRows("Component", "Component", "Attributes", "KeyPath", "Directory_").Where(c => c[2] is { } key && removed.Contains(key)))
        {
            var other = registry.FirstOrDefault(r => r[4] == owner[0] && !removed.Contains(r[0]!));
            var attributes = int.Parse(owner[1]!, CultureInfo.InvariantCulture);
            if (other is not null)
            {
                edit.Execute("UPDATE `Component` SET `KeyPath` = ? WHERE `Component` = ?", other[0], owner[0]);
                continue;
            }

            edit.Execute("UPDATE `Component` SET `KeyPath` = ?, `Attributes` = ? WHERE `Component` = ?", null, attributes & ~ComponentRegistryKeyPath, owner[0]);
            EnsureTable(reference, edit, MsiTables.CreateFolder);
            if (!edit.ReadRows("CreateFolder", "Directory_", "Component_").Any(r => r[0] == owner[3] && r[1] == owner[0]))
            {
                edit.Execute("INSERT INTO `CreateFolder` (`Directory_`, `Component_`) VALUES (?, ?)", owner[3], owner[0]);
            }

            EnsureActions(reference, edit, ("RemoveFolders", 3600), ("CreateFolders", 3700));
        }

        foreach (var value in request.SetRegistry)
        {
            var match = registry.FirstOrDefault(r => Matches(r, value));
            if (match is not null)
            {
                edit.Execute("UPDATE `Registry` SET `Value` = ? WHERE `Registry` = ?", value.Value, match[0]);
            }
            else
            {
                AddRegistryValue(reference, edit, value);
            }
        }

        if (request.RemoveShortcuts.Count > 0)
        {
            var shortcuts = reference.ReadRows("Shortcut", "Shortcut", "Name");
            foreach (var name in request.RemoveShortcuts)
            {
                var matches = shortcuts.Where(r => string.Equals(LongName(r[1]), name, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(LongName(r[1]), name + ".lnk", StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count == 0)
                {
                    found.Add(Error(TransformCodes.ShortcutNotFound,
                        $"The shortcut '{name}' is not in the MSI. Shortcuts: {string.Join(", ", shortcuts.Select(r => LongName(r[1])).Order(StringComparer.Ordinal))}."));
                    continue;
                }

                foreach (var row in matches)
                {
                    edit.Execute("DELETE FROM `Shortcut` WHERE `Shortcut` = ?", row[0]);
                    if (reference.TableExists("MsiShortcutProperty"))
                    {
                        edit.Execute("DELETE FROM `MsiShortcutProperty` WHERE `Shortcut_` = ?", row[0]);
                    }
                }
            }
        }

        if (request.DisableFiles.Count > 0)
        {
            DisableFiles(request, reference, edit, found);
        }
    }

    private static void DisableFiles(TransformRequest request, MsiDatabase reference, MsiDatabase edit, List<Diagnostic> found)
    {
        var directories = reference.ReadRows("Directory", "Directory", "Directory_Parent", "DefaultDir")
            .ToDictionary(r => r[0]!, r => (Parent: r[1], Name: TargetName(r[2])), StringComparer.Ordinal);
        var componentDirs = reference.ReadRows("Component", "Component", "Directory_").ToDictionary(r => r[0]!, r => r[1]!, StringComparer.Ordinal);
        var files = reference.ReadRows("File", "File", "Component_", "FileName")
            .Select(r => (Component: r[1]!, Name: LongName(r[2]), Path: RelativePath(r[1]!, LongName(r[2]), componentDirs, directories)))
            .ToList();
        foreach (var wanted in request.DisableFiles)
        {
            var normalized = wanted.Replace('/', '\\').Trim('\\');
            var matches = normalized.Contains('\\')
                ? files.Where(f => string.Equals(f.Path, normalized, StringComparison.OrdinalIgnoreCase)).ToList()
                : files.Where(f => string.Equals(f.Name, normalized, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count != 1)
            {
                found.Add(Error(TransformCodes.FileNotFound, matches.Count == 0
                    ? $"The file '{wanted}' is not in the MSI. Give its path below the install folder, for example bin\\tool.exe."
                    : $"'{wanted}' matches {matches.Count} files ({string.Join(", ", matches.Select(m => m.Path ?? m.Name))}). Give the path below the install folder."));
                continue;
            }

            var component = matches[0].Component;
            var others = files.Count(f => f.Component == component) - 1;
            if (others > 0)
            {
                found.Add(new Diagnostic(TransformCodes.FileSharesComponent, Severity.Warning,
                    $"'{wanted}' shares its component with {others} other file(s); they are not installed either."));
            }

            edit.Execute("UPDATE `Component` SET `Condition` = ? WHERE `Component` = ?", "0", component);
        }
    }

    /// <summary>Path of a file below INSTALLDIR (for example <c>bin\tool.exe</c>), or null when the file is elsewhere.</summary>
    private static string? RelativePath(string component, string name, Dictionary<string, string> componentDirs,
        Dictionary<string, (string? Parent, string Name)> directories)
    {
        var segments = new List<string> { name };
        var at = componentDirs.GetValueOrDefault(component);
        for (var guard = 0; at is not null && guard < 256; guard++)
        {
            if (at == "INSTALLDIR")
            {
                segments.Reverse();
                return string.Join('\\', segments);
            }

            if (!directories.TryGetValue(at, out var dir))
            {
                return null;
            }

            if (dir.Name != ".")
            {
                segments.Add(dir.Name);
            }

            at = dir.Parent;
        }

        return null;
    }

    private static string TargetName(string? defaultDir)
    {
        var target = (defaultDir ?? "").Split(':')[0];
        return LongName(target);
    }

    private static string LongName(string? name) => name is null ? "" : name.Contains('|') ? name[(name.IndexOf('|') + 1)..] : name;

    private static int RootNumber(string root) => root switch
    {
        "HKCR" => 0,
        "HKCU" => 1,
        "HKLM" => 2,
        "HKU" => 3,
        _ => -1,
    };

    private static bool Matches(string?[] row, TransformRegistryValue value) =>
        row[1] == RootNumber(value.Root).ToString(CultureInfo.InvariantCulture)
        && string.Equals(row[2], value.Key, StringComparison.OrdinalIgnoreCase)
        && string.Equals(row[3] ?? "", value.Name ?? "", StringComparison.OrdinalIgnoreCase);

    private static string Describe(TransformRegistryValue value) => $"{value.Root}\\{value.Key} '{value.Name ?? "(default)"}'";

    /// <summary>Adds a registry value in its own new component (registry key path) of the first top-level feature.</summary>
    private static void AddRegistryValue(MsiDatabase reference, MsiDatabase edit, TransformRegistryValue value)
    {
        var properties = ReadColumn(reference, "Property", "Property", "Value");
        var ns = Guid.TryParse(properties.GetValueOrDefault("UpgradeCode"), out var upgrade) ? upgrade : TransformNamespace;
        var seed = $"transform-registry|{value.Root}|{value.Key.ToLowerInvariant()}|{(value.Name ?? "").ToLowerInvariant()}";
        var hash = DeterministicGuid.Create(TransformNamespace, seed).ToString("N")[..12].ToUpperInvariant();
        var registryId = "InstalloTrReg_" + hash;
        var componentId = "InstalloTrComp_" + hash;

        EnsureTable(reference, edit, MsiTables.Registry);
        var is64 = (reference.SummaryInfo.Template ?? "").Contains("64", StringComparison.Ordinal);
        var directory = reference.ReadRows("Directory", "Directory").Any(r => r[0] == "INSTALLDIR") ? "INSTALLDIR" : "TARGETDIR";
        edit.Execute("INSERT INTO `Component` (`Component`, `ComponentId`, `Directory_`, `Attributes`, `Condition`, `KeyPath`) VALUES (?, ?, ?, ?, ?, ?)",
            componentId, DeterministicGuid.CreateMsiString(ns, seed), directory, ComponentRegistryKeyPath | (is64 ? Component64Bit : 0), null, registryId);
        edit.Execute("INSERT INTO `Registry` (`Registry`, `Root`, `Key`, `Name`, `Value`, `Component_`) VALUES (?, ?, ?, ?, ?, ?)",
            registryId, RootNumber(value.Root), value.Key, value.Name, value.Value, componentId);

        var feature = reference.ReadRows("Feature", "Feature", "Feature_Parent", "Display")
            .Where(r => r[1] is null)
            .OrderBy(r => int.TryParse(r[2], out var display) && display > 0 ? display : int.MaxValue)
            .ThenBy(r => r[0], StringComparer.Ordinal)
            .First()[0];
        edit.Execute("INSERT INTO `FeatureComponents` (`Feature_`, `Component_`) VALUES (?, ?)", feature, componentId);

        EnsureActions(reference, edit, ("RemoveRegistryValues", 2600), ("WriteRegistryValues", 5000));
    }

    /// <summary>Adds standard actions to InstallExecuteSequence when the MSI does not run them yet.</summary>
    private static void EnsureActions(MsiDatabase reference, MsiDatabase edit, params (string Action, int Sequence)[] actions)
    {
        foreach (var (action, sequence) in actions)
        {
            if (!edit.ReadRows("InstallExecuteSequence", "Action").Any(r => r[0] == action))
            {
                edit.Execute("INSERT INTO `InstallExecuteSequence` (`Action`, `Condition`, `Sequence`) VALUES (?, ?, ?)", action, null, sequence);
            }
        }
    }

    /// <summary>Creates a table (and its _Validation rows) when the MSI does not have it yet.</summary>
    private static void EnsureTable(MsiDatabase reference, MsiDatabase edit, TableDefinition table)
    {
        if (reference.TableExists(table.Name) || edit.TableExists(table.Name))
        {
            return;
        }

        edit.Execute(table.ToCreateSql());
        if (!reference.TableExists("_Validation"))
        {
            return;
        }

        foreach (var v in table.ValidationRows())
        {
            edit.Execute(
                "INSERT INTO `_Validation` (`Table`, `Column`, `Nullable`, `MinValue`, `MaxValue`, `KeyTable`, `KeyColumn`, `Category`, `Set`, `Description`) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)",
                v.Table, v.Column, v.Nullable, v.MinValue is null ? null : checked((int)v.MinValue.Value), v.MaxValue is null ? null : checked((int)v.MaxValue.Value),
                v.KeyTable, v.KeyColumn, v.Category, v.Set, v.Description);
        }
    }
}
