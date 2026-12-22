using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Installo.Core.Cab;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>Writes a planned project as a merge module (.msm) instead of a product package (YAML <c>module:</c>).</summary>
/// <remarks>
/// The planner builds the rows as for a product; this writer turns them into a module. Product tables (Feature, FeatureComponents,
/// Media, Upgrade and the product properties) are left out. Every identifier the package defines (directories, components, files,
/// registry rows, custom actions ...) gets the module suffix <c>.GUID</c> so it cannot collide in the package that merges it, and every
/// reference to it is rewritten: key columns, and <c>[#file]</c>, <c>[$component]</c>, <c>[DIRECTORY]</c> in formatted text and conditions.
/// The install folder becomes <c>MergeRedirectFolder</c> below <c>TARGETDIR</c>, which the consuming package redirects. Sequence rows become
/// Module*Sequence rows: standard actions keep their number, custom actions are placed after the action before them.
/// </remarks>
internal static partial class MergeModuleWriter
{
    /// <summary>Name of the cabinet stream of a merge module.</summary>
    public const string CabinetStream = "MergeModule.CABinet";

    /// <summary>The directory a consuming package redirects to its own folder.</summary>
    public const string RedirectFolder = "MergeRedirectFolder";

    /// <summary>Product tables that a module never carries.</summary>
    private static readonly HashSet<string> ProductTables = new(StringComparer.Ordinal)
    {
        "Property", "Feature", "FeatureComponents", "Media", "Upgrade", "Error", "ActionText", "UIText",
    };

    /// <summary>Standard actions that belong to the product (upgrade handling, UI); they are not written into the module sequences.</summary>
    private static readonly HashSet<string> ProductActions = new(StringComparer.Ordinal)
    {
        "FindRelatedProducts", "MigrateFeatureStates", "RemoveExistingProducts", "ExecuteAction", "LaunchConditions", "ValidateProductID",
    };

    private static readonly (TableDefinition Real, TableDefinition Module)[] Sequences =
    [
        (MsiTables.InstallExecuteSequence, SequenceTable("ModuleInstallExecuteSequence")),
        (MsiTables.InstallUISequence, SequenceTable("ModuleInstallUISequence")),
        (MsiTables.AdminExecuteSequence, SequenceTable("ModuleAdminExecuteSequence")),
        (MsiTables.AdminUISequence, SequenceTable("ModuleAdminUISequence")),
        (MsiTables.AdvtExecuteSequence, SequenceTable("ModuleAdvtExecuteSequence")),
    ];

    /// <summary>The ModuleSignature table.</summary>
    internal static readonly TableDefinition ModuleSignature = new("ModuleSignature",
        new ColumnDefinition("ModuleID", ColumnType.Char, 72, false, true, false, Category: ColumnCategory.Identifier),
        new ColumnDefinition("Language", ColumnType.Short, 0, false, true, false, 0, 32767),
        new ColumnDefinition("Version", ColumnType.Char, 32, false, false, false, Category: ColumnCategory.Version));

    private static readonly TableDefinition ModuleComponents = new("ModuleComponents",
        new ColumnDefinition("Component", ColumnType.Char, 72, false, true, false, KeyTable: "Component", KeyColumn: 1, Category: ColumnCategory.Identifier),
        new ColumnDefinition("ModuleID", ColumnType.Char, 72, false, true, false, KeyTable: "ModuleSignature", KeyColumn: 1, Category: ColumnCategory.Identifier),
        new ColumnDefinition("Language", ColumnType.Short, 0, false, true, false, 0, 32767, "ModuleSignature", 2));

    private static readonly TableDefinition ModuleDependency = new("ModuleDependency",
        new ColumnDefinition("ModuleID", ColumnType.Char, 72, false, true, false, KeyTable: "ModuleSignature", KeyColumn: 1, Category: ColumnCategory.Identifier),
        new ColumnDefinition("ModuleLanguage", ColumnType.Short, 0, false, true, false, 0, 32767, "ModuleSignature", 2),
        new ColumnDefinition("RequiredID", ColumnType.Char, 72, false, true, false, Category: ColumnCategory.Identifier),
        new ColumnDefinition("RequiredLanguage", ColumnType.Short, 0, false, true, false, 0, 32767),
        new ColumnDefinition("RequiredVersion", ColumnType.Char, 32, true, false, false, Category: ColumnCategory.Version));

    private static readonly TableDefinition ModuleExclusion = new("ModuleExclusion",
        new ColumnDefinition("ModuleID", ColumnType.Char, 72, false, true, false, KeyTable: "ModuleSignature", KeyColumn: 1, Category: ColumnCategory.Identifier),
        new ColumnDefinition("ModuleLanguage", ColumnType.Short, 0, false, true, false, 0, 32767, "ModuleSignature", 2),
        new ColumnDefinition("ExcludedID", ColumnType.Char, 72, false, true, false, Category: ColumnCategory.Identifier),
        new ColumnDefinition("ExcludedLanguage", ColumnType.Short, 0, false, true, false, -32767, 32767),
        new ColumnDefinition("ExcludedMinVersion", ColumnType.Char, 32, true, false, false, Category: ColumnCategory.Version),
        new ColumnDefinition("ExcludedMaxVersion", ColumnType.Char, 32, true, false, false, Category: ColumnCategory.Version));

    private static TableDefinition SequenceTable(string name) => new(name,
        new ColumnDefinition("Action", ColumnType.Char, 72, false, true, false, Category: ColumnCategory.Identifier),
        new ColumnDefinition("Sequence", ColumnType.Short, 0, true, false, false, -4, 32767),
        new ColumnDefinition("BaseAction", ColumnType.Char, 72, true, false, false, KeyTable: name, KeyColumn: 1, Category: ColumnCategory.Identifier),
        new ColumnDefinition("After", ColumnType.Short, 0, true, false, false, 0, 1),
        new ColumnDefinition("Condition", ColumnType.Char, 255, true, false, false, Category: ColumnCategory.Condition));

    [GeneratedRegex(@"\[([#!$]?)([A-Za-z_][A-Za-z0-9_.]*)\]")]
    private static partial Regex FormattedReference();

    [GeneratedRegex(@"(?<![A-Za-z0-9_.\]])([$?])([A-Za-z_][A-Za-z0-9_.]*)")]
    private static partial Regex ConditionComponent();

    /// <summary>Converts the plan and writes the module. Returns false after reporting an error.</summary>
    public static bool Write(PackagePlan plan, InstalloProject project, string msmPath, string intermediateDirectory, List<Diagnostic> diagnostics,
        CancellationToken cancellationToken = default)
    {
        var module = project.Module!;
        var rows = Convert(plan, project, module, out var cabinet, diagnostics);
        if (rows is null)
        {
            return false;
        }

        var cabPath = Path.Combine(intermediateDirectory, "installo-" + Guid.NewGuid().ToString("N") + ".cab");
        try
        {
            if (cabinet.Count > 0)
            {
                var builder = new CabinetBuilder();
                foreach (var entry in cabinet)
                {
                    builder.Add(entry.SourcePath, entry.Key);
                }

                builder.Build(cabPath, CabCompression.Mszip, cancellationToken);
            }

            using (var db = MsiDatabase.Create(msmPath))
            {
                db.SetCodepage(plan.Codepage);
                var tables = new List<TableDefinition> { MsiTables.Validation };
                tables.AddRange(rows.UsedTables);
                foreach (var table in tables)
                {
                    db.Execute(table.ToCreateSql());
                }

                const string validationSql =
                    "INSERT INTO `_Validation` (`Table`, `Column`, `Nullable`, `MinValue`, `MaxValue`, `KeyTable`, `KeyColumn`, `Category`, `Set`, `Description`) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)";
                foreach (var v in tables.SelectMany(t => t.ValidationRows()))
                {
                    db.Execute(validationSql, v.Table, v.Column, v.Nullable,
                        v.MinValue is null ? null : checked((int)v.MinValue.Value), v.MaxValue is null ? null : checked((int)v.MaxValue.Value),
                        v.KeyTable, v.KeyColumn, v.Category, v.Set, v.Description);
                }

                foreach (var table in rows.UsedTables)
                {
                    var sql = $"INSERT INTO `{table.Name}` ({string.Join(", ", table.Columns.Select(c => $"`{c.Name}`"))}) VALUES ({string.Join(", ", table.Columns.Select(_ => "?"))})";
                    foreach (var row in rows.Rows(table))
                    {
                        db.Execute(sql, row);
                    }
                }

                if (cabinet.Count > 0)
                {
                    db.Execute("INSERT INTO `_Streams` (`Name`, `Data`) VALUES (?, ?)", CabinetStream, new FileInfo(cabPath));
                }

                var summary = db.SummaryInfo;
                summary.Codepage = plan.Codepage;
                summary.Title = "Merge Module";
                summary.Subject = module.Id;
                summary.Author = module.Manufacturer;
                summary.Comments = module.Description;
                summary.Keywords = "MergeModule, MSI";
                summary.Template = plan.Template.Split(';')[0] + ";" + module.Language.ToString(CultureInfo.InvariantCulture);
                summary.RevisionNumber = "{" + module.Guid.ToString("D").ToUpperInvariant() + "}";
                summary.CreateTime = plan.Timestamp;
                summary.LastSaveTime = plan.Timestamp;
                summary.PageCount = 200;
                summary.WordCount = 0;
                summary.CreatingApplication = "Installo";
                summary.Security = 2;
                db.Commit();
            }

            MsiPackageWriter.FixRootEntryTime(msmPath, plan.Timestamp);
            return true;
        }
        finally
        {
            try
            {
                File.Delete(cabPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Leftover scratch file in the intermediate folder; harmless.
            }
        }
    }

    /// <summary>The module rows, and the cabinet files under their new keys in File.Sequence order. Null after an error.</summary>
    internal static RowSet? Convert(PackagePlan plan, InstalloProject project, ModuleSpec module, out List<CabEntry> cabinet, List<Diagnostic> diagnostics)
    {
        cabinet = [];
        var source = plan.Rows;
        var errors = false;
        void Refuse(string what)
        {
            diagnostics.Add(new Diagnostic(MergeModuleCodes.NotSupportedInModule, Severity.Error,
                $"{what} cannot be part of a merge module. Remove it from the module YAML; the product that merges the module can add it."));
            errors = true;
        }

        if (plan.Ui is not null)
        {
            Refuse("An installer UI");
        }

        var kept = new List<TableDefinition>();
        foreach (var table in source.UsedTables)
        {
            if (ProductTables.Contains(table.Name) || Sequences.Any(s => s.Real.Name == table.Name))
            {
                continue;
            }

            if (!MsiTables.All.Contains(table))
            {
                Refuse($"The table {table.Name} (an Installo extension such as firewall rules, IIS, SQL or scheduled tasks)");
                continue;
            }

            if (table.Name is "Dialog" or "Control" or "ControlEvent" or "ControlCondition" or "EventMapping" or "TextStyle" or "RadioButton"
                or "CheckBox" or "ListBox" or "ComboBox" or "ListView" or "Billboard" or "BBControl" or "MsiEmbeddedUI")
            {
                Refuse($"The UI table {table.Name}");
                continue;
            }

            kept.Add(table);
        }

        if (errors)
        {
            return null;
        }

        var suffix = "." + module.Suffix;
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Binary rows are streams named "Binary.<key>", and stream names stop at 62 characters.
        string Rename(string id, int max = 72)
        {
            if (ids.TryGetValue(id, out var known))
            {
                return known;
            }

            var name = id + suffix;
            if (name.Length > max)
            {
                var hash = System.Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..8];
                name = id[..Math.Max(0, max - suffix.Length - 9)] + "_" + hash + suffix;
            }

            if (!used.Add(name))
            {
                throw new InvalidOperationException($"The module identifier '{name}' is not unique.");
            }

            ids[id] = name;
            return name;
        }

        // Directories: the install folder becomes MergeRedirectFolder; folders on the way to it disappear when nothing else uses them.
        var directories = source.Rows(MsiTables.Directory).ToList();
        var parents = directories.ToDictionary(r => (string)r[0]!, r => r[1] as string, StringComparer.Ordinal);
        var chain = new HashSet<string>(StringComparer.Ordinal);
        for (var at = parents.GetValueOrDefault("INSTALLDIR"); at is not null && at != "TARGETDIR"; at = parents.GetValueOrDefault(at))
        {
            if (!PackagePlanner.StandardFolderIds.Contains(at))
            {
                chain.Add(at);
            }
        }

        var componentDirectory = Column(MsiTables.Component, "Directory_");
        if (directories.Any(r => !chain.Contains((string)r[0]!) && (string)r[0]! != "INSTALLDIR" && r[1] is string parent && chain.Contains(parent))
            || source.Rows(MsiTables.Component).Any(r => r[componentDirectory] is string d && chain.Contains(d)))
        {
            chain.Clear();
        }

        var directoryIds = new Dictionary<string, string>(StringComparer.Ordinal) { ["INSTALLDIR"] = RedirectFolder };
        used.Add(RedirectFolder);
        ids["INSTALLDIR"] = RedirectFolder;
        foreach (var row in directories)
        {
            var id = (string)row[0]!;
            if (id is not ("TARGETDIR" or "INSTALLDIR") && !PackagePlanner.StandardFolderIds.Contains(id) && !chain.Contains(id))
            {
                directoryIds[id] = Rename(id);
            }
        }

        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        var components = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var table in kept.Where(t => t.Name != "Directory"))
        {
            var first = table.Columns[0];
            if (!first.PrimaryKey || first.KeyTable is not null || first.Category is not ColumnCategory.Identifier || table.Name is "Icon")
            {
                continue;
            }

            foreach (var row in source.Rows(table))
            {
                var name = Rename((string)row[0]!, table.Name == "Binary" ? 55 : 72);
                if (table.Name == "File")
                {
                    files[(string)row[0]!] = name;
                }
                else if (table.Name == "Component")
                {
                    components[(string)row[0]!] = name;
                }
            }
        }

        string Formatted(string text, bool condition)
        {
            text = FormattedReference().Replace(text, m =>
            {
                var map = m.Groups[1].Value switch { "#" or "!" => files, "$" => components, _ => directoryIds };
                return map.TryGetValue(m.Groups[2].Value, out var renamed) ? "[" + m.Groups[1].Value + renamed + "]" : m.Value;
            });
            return condition
                ? ConditionComponent().Replace(text, m => components.TryGetValue(m.Groups[2].Value, out var renamed) ? m.Groups[1].Value + renamed : m.Value)
                : text;
        }

        var result = new RowSet();
        foreach (var table in kept)
        {
            foreach (var original in source.Rows(table))
            {
                var row = (object?[])original.Clone();
                if (table.Name == "Directory")
                {
                    var id = (string)row[0]!;
                    if (chain.Contains(id))
                    {
                        continue;
                    }

                    if (id == "INSTALLDIR")
                    {
                        result.Add(table, RedirectFolder, "TARGETDIR", ".");
                        continue;
                    }
                }

                for (var i = 0; i < row.Length; i++)
                {
                    if (row[i] is not string text)
                    {
                        continue;
                    }

                    var column = table.Columns[i];
                    if (column.Category is ColumnCategory.Identifier or ColumnCategory.CustomSource || column.KeyTable is not null)
                    {
                        if (!(table.Name == "Property" && i == 0) && ids.TryGetValue(text, out var renamed))
                        {
                            row[i] = renamed;
                        }
                    }
                    else if (column.Category is not (ColumnCategory.Guid or ColumnCategory.Filename or ColumnCategory.DefaultDir or ColumnCategory.Version or ColumnCategory.Cabinet))
                    {
                        row[i] = Formatted(text, column.Category == ColumnCategory.Condition);
                    }
                }

                if (table.Name == "File")
                {
                    row[Column(table, "Sequence")] = cabinet.Count + 1;
                    var entry = plan.CabinetFiles.First(e => e.Key == (string)original[0]!);
                    cabinet.Add(new CabEntry(entry.SourcePath, (string)row[0]!));
                }

                result.Add(table, row);
            }
        }

        foreach (var (name, _) in project.Properties.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (source.FindByKey(MsiTables.Property, [name, null]) is { } property)
            {
                result.Add(MsiTables.Property, property[0], property[1]);
            }
        }

        AddSequences(source, result, ids, s => Formatted(s, condition: true));

        // mergemod.cub (ICEM04) wants FeatureComponents and the sequence tables present and empty in a module.
        result.Ensure(MsiTables.FeatureComponents);
        foreach (var (real, moduleTable) in Sequences)
        {
            if (result.Has(moduleTable))
            {
                result.Ensure(real);
            }
        }

        var language = module.Language;
        result.Add(ModuleSignature, module.ModuleId, language, module.Version);
        foreach (var component in components.Values)
        {
            result.Add(ModuleComponents, component, module.ModuleId, language);
        }

        foreach (var dependency in module.Dependencies)
        {
            result.Add(ModuleDependency, module.ModuleId, language, dependency.ModuleId, dependency.Language, dependency.MinVersion);
        }

        foreach (var exclusion in module.Exclusions)
        {
            result.Add(ModuleExclusion, module.ModuleId, language, exclusion.ModuleId, exclusion.Language, exclusion.MinVersion, exclusion.MaxVersion);
        }

        return result;
    }

    /// <summary>Writes the Module*Sequence rows: standard actions with their number, others after the action before them.</summary>
    private static void AddSequences(RowSet source, RowSet result, Dictionary<string, string> ids, Func<string, string> condition)
    {
        foreach (var (real, moduleTable) in Sequences)
        {
            var standard = StandardActions.ForTable(real.Name)!;
            string? previous = null;
            var pendingFirst = new List<object?[]>();
            foreach (var row in source.Rows(real).Where(r => r[2] is int).OrderBy(r => (int)r[2]!))
            {
                var action = (string)row[0]!;
                var text = row[1] is string c ? condition(c) : null;
                if (ids.TryGetValue(action, out var renamed))
                {
                    if (previous is null)
                    {
                        pendingFirst.Add([renamed, null, null, 0, text]);
                    }
                    else
                    {
                        result.Add(moduleTable, renamed, null, previous, 1, text);
                    }

                    previous = renamed;
                }
                else if (standard.Any(a => a.Name == action) && !ProductActions.Contains(action))
                {
                    result.Add(moduleTable, action, (int)row[2]!, null, null, text);
                    foreach (var first in pendingFirst)
                    {
                        first[2] = action;
                        result.Add(moduleTable, first);
                    }

                    pendingFirst.Clear();
                    previous = action;
                }
            }
        }
    }

    private static int Column(TableDefinition table, string name) => table.Columns.ToList().FindIndex(c => c.Name == name);
}
