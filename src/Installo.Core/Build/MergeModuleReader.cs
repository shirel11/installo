using Installo.Core.Cab;
using Installo.Core.Diagnostics;
using Installo.Core.Msi;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>A row of one of the Module*Sequence tables.</summary>
/// <param name="Action">Action name.</param>
/// <param name="Sequence">Fixed sequence number, or null when the action is placed relative to <paramref name="BaseAction"/>.</param>
/// <param name="BaseAction">Action this one is placed next to.</param>
/// <param name="After">1 for after the base action, 0 for before.</param>
/// <param name="Condition">Action condition.</param>
internal sealed record ModuleSequenceRow(string Action, int? Sequence, string? BaseAction, int? After, string? Condition);

/// <summary>A ModuleDependency row.</summary>
internal sealed record ModuleDependencyRow(string RequiredId, string? RequiredVersion);

/// <summary>A ModuleExclusion row.</summary>
internal sealed record ModuleExclusionRow(string ExcludedId, string? MinVersion, string? MaxVersion);

/// <summary>A ModuleConfiguration row: an item the author of the consuming package can set.</summary>
/// <param name="Name">Item name, used as <c>[=Name]</c> in ModuleSubstitution values.</param>
/// <param name="Format">0 text, 1 key, 2 integer, 3 bitfield.</param>
/// <param name="ContextData">For a bitfield, the mask of the bits the item changes.</param>
/// <param name="DefaultValue">Value used when the package gives none.</param>
/// <param name="Attributes">2 (NonNullable): the item must have a value.</param>
internal sealed record ModuleConfigurationItem(string Name, int Format, string? ContextData, string? DefaultValue, int Attributes);

/// <summary>A ModuleSubstitution row: a cell of the module whose value comes from configuration items.</summary>
/// <param name="Table">Table of the cell.</param>
/// <param name="Row">Primary key values of the row, separated by semicolons.</param>
/// <param name="Column">Column of the cell.</param>
/// <param name="Value">New value, with <c>[=Name]</c> references to items.</param>
internal sealed record ModuleSubstitutionRow(string Table, string Row, string Column, string? Value);

/// <summary>What the merge needs from a .msm file, read through msi.dll.</summary>
internal sealed class MergeModuleData
{
    /// <summary>The module file.</summary>
    public required string Path { get; init; }

    /// <summary>ModuleSignature.ModuleID: the module name followed by a GUID with underscores.</summary>
    public required string ModuleId { get; init; }

    /// <summary>ModuleSignature.Language (0 is neutral).</summary>
    public int Language { get; init; }

    /// <summary>ModuleSignature.Version.</summary>
    public string Version { get; init; } = "";

    /// <summary>Platform part of the summary Template (for example Intel or x64).</summary>
    public string? Platform { get; init; }

    /// <summary>True for a 64-bit module.</summary>
    public bool Is64Bit => Platform is not null && Platform.Contains("64", StringComparison.Ordinal);

    /// <summary>The module name without the GUID suffix.</summary>
    public string Name
    {
        get
        {
            var dot = ModuleId.LastIndexOf('.');
            return dot > 0 ? ModuleId[..dot] : ModuleId;
        }
    }

    /// <summary>ModuleDependency rows.</summary>
    public List<ModuleDependencyRow> Dependencies { get; } = [];

    /// <summary>ModuleExclusion rows.</summary>
    public List<ModuleExclusionRow> Exclusions { get; } = [];

    /// <summary>ModuleSubstitution rows.</summary>
    public List<ModuleSubstitutionRow> Substitutions { get; } = [];

    /// <summary>ModuleConfiguration rows.</summary>
    public List<ModuleConfigurationItem> Configuration { get; } = [];

    /// <summary>Component keys listed by ModuleComponents.</summary>
    public List<string> ModuleComponents { get; } = [];

    /// <summary>Rows of the tables that are merged generically, in the order of <see cref="MsiTables.All"/>. Directory and Property are included.</summary>
    public List<(TableDefinition Table, List<object?[]> Rows)> Tables { get; } = [];

    /// <summary>Module sequence rows by the name of the real sequence table (for example InstallExecuteSequence).</summary>
    public Dictionary<string, List<ModuleSequenceRow>> Sequences { get; } = new(StringComparer.Ordinal);

    /// <summary>Tables with rows that Installo cannot merge.</summary>
    public List<string> UnsupportedTables { get; } = [];

    /// <summary>Folder with the files of MergeModule.CABinet (named by File key), or null when the module has no cabinet.</summary>
    public string? CabinetDirectory { get; set; }

    /// <summary>Rows of a merged table (empty when the module has none).</summary>
    public List<object?[]> RowsOf(TableDefinition table) =>
        Tables.FirstOrDefault(t => t.Table.Name == table.Name).Rows ?? [];
}

/// <summary>Reads a merge module (.msm) read-only, without mergemod.dll.</summary>
internal static class MergeModuleReader
{
    private const string CabinetStream = "MergeModule.CABinet";

    private static readonly (string Module, string Real)[] SequenceTables =
    [
        ("ModuleInstallExecuteSequence", "InstallExecuteSequence"),
        ("ModuleInstallUISequence", "InstallUISequence"),
        ("ModuleAdminExecuteSequence", "AdminExecuteSequence"),
        ("ModuleAdminUISequence", "AdminUISequence"),
        ("ModuleAdvtExecuteSequence", "AdvtExecuteSequence"),
    ];

    /// <summary>Tables of a module that are never merged as they are: module metadata, and package-level tables the package builds itself.</summary>
    private static readonly HashSet<string> NotMerged = new(StringComparer.Ordinal)
    {
        "_Validation", "ModuleSignature", "ModuleComponents", "ModuleDependency", "ModuleExclusion", "ModuleSubstitution", "ModuleConfiguration",
        "ModuleIgnoreTable", "ModuleInstallExecuteSequence", "ModuleInstallUISequence", "ModuleAdminExecuteSequence",
        "ModuleAdminUISequence", "ModuleAdvtExecuteSequence", "Media", "Feature", "FeatureComponents", "Upgrade", "MergeModule.CABinet",
    };

    /// <summary>Reads the module. Returns null after reporting an error.</summary>
    /// <param name="path">Full path of the .msm.</param>
    /// <param name="scratch">Folder for the extracted cabinet and binary streams; created when needed.</param>
    /// <param name="tempFiles">Receives every file written to <paramref name="scratch"/>.</param>
    /// <param name="tempDirectories">Receives every folder created below <paramref name="scratch"/>.</param>
    /// <param name="report">Receives diagnostics (severity, code, message).</param>
    public static MergeModuleData? Read(string path, string scratch, List<string> tempFiles, List<string> tempDirectories, Action<Severity, string, string> report)
    {
        try
        {
            using var db = MsiDatabase.OpenReadOnly(path);
            return ReadDatabase(db, path, scratch, tempFiles, tempDirectories, report);
        }
        catch (MsiException ex)
        {
            report(Severity.Error, MergeModuleCodes.ModuleUnreadable, $"The merge module '{path}' could not be read: {ex.Message}");
            return null;
        }
        catch (CabinetException ex)
        {
            report(Severity.Error, MergeModuleCodes.ModuleCabinet, $"The cabinet of the merge module '{path}' could not be extracted: {ex.Message}");
            return null;
        }
    }

    private static MergeModuleData? ReadDatabase(MsiDatabase db, string path, string scratch, List<string> tempFiles, List<string> tempDirectories, Action<Severity, string, string> report)
    {
        var signature = db.ReadRows("ModuleSignature", "ModuleID", "Language", "Version").FirstOrDefault();
        if (signature is null || string.IsNullOrWhiteSpace(signature[0]))
        {
            report(Severity.Error, MergeModuleCodes.ModuleUnreadable,
                $"'{path}' is not a merge module: it has no ModuleSignature row. A merge module (.msm) is an MSI database with a ModuleSignature table.");
            return null;
        }

        string? platform = null;
        try
        {
            platform = db.SummaryInfo.Template?.Split(';')[0].Trim();
        }
        catch (MsiException)
        {
            // Without summary information the platform check is skipped.
        }

        var module = new MergeModuleData
        {
            Path = path,
            ModuleId = signature[0]!,
            Language = int.TryParse(signature[1], out var language) ? language : 0,
            Version = signature[2] ?? "",
            Platform = platform,
        };

        foreach (var row in db.ReadRows("ModuleDependency", "RequiredID", "RequiredVersion"))
        {
            module.Dependencies.Add(new ModuleDependencyRow(row[0]!, row[1]));
        }

        foreach (var row in db.ReadRows("ModuleExclusion", "ExcludedID", "ExcludedMinVersion", "ExcludedMaxVersion"))
        {
            module.Exclusions.Add(new ModuleExclusionRow(row[0]!, row[1], row[2]));
        }

        foreach (var row in db.ReadRows("ModuleSubstitution", "Table", "Row", "Column", "Value"))
        {
            module.Substitutions.Add(new ModuleSubstitutionRow(row[0]!, row[1] ?? "", row[2]!, row[3]));
        }

        foreach (var row in db.ReadRows("ModuleConfiguration", "Name", "Format", "ContextData", "DefaultValue", "Attributes"))
        {
            module.Configuration.Add(new ModuleConfigurationItem(row[0]!, ToInt(row[1]) ?? 0, row[2], row[3], ToInt(row[4]) ?? 0));
        }
        foreach (var row in db.ReadRows("ModuleComponents", "Component"))
        {
            module.ModuleComponents.Add(row[0]!);
        }

        var ignored = db.ReadRows("ModuleIgnoreTable", "Table").Select(r => r[0]!).ToHashSet(StringComparer.Ordinal);
        foreach (var (moduleTable, real) in SequenceTables)
        {
            var rows = db.ReadRows(moduleTable, "Action", "Sequence", "BaseAction", "After", "Condition")
                .Select(r => new ModuleSequenceRow(r[0]!, ToInt(r[1]), r[2], ToInt(r[3]), r[4])).ToList();
            if (rows.Count > 0)
            {
                module.Sequences[real] = rows;
            }
        }

        var blobs = 0;
        string? blobDirectory = null;
        foreach (var table in MsiTables.All)
        {
            if (!db.TableExists(table.Name) || ignored.Contains(table.Name))
            {
                continue;
            }

            if (NotMerged.Contains(table.Name))
            {
                continue;
            }

            if (StandardActions.ForTable(table.Name) is not null)
            {
                if (HasRows(db, table.Name))
                {
                    module.UnsupportedTables.Add(table.Name + " (use the Module" + table.Name + " table in a merge module)");
                }

                continue;
            }

            var rows = new List<object?[]>();
            try
            {
                ReadTable(db, table, rows, ref blobs, ref blobDirectory, scratch, tempFiles, tempDirectories);
            }
            catch (MsiException ex)
            {
                report(Severity.Error, MergeModuleCodes.UnsupportedTable,
                    $"Table {table.Name} of the merge module '{path}' does not have the layout Installo expects ({ex.Message}). Rebuild the module with a current tool.");
                return null;
            }

            if (rows.Count > 0)
            {
                module.Tables.Add((table, rows));
            }
        }

        var tableNames = new List<string>();
        foreach (var record in db.Query("SELECT `Name` FROM `_Tables`"))
        {
            using (record)
            {
                tableNames.Add(record.GetString(1)!);
            }
        }

        foreach (var name in tableNames)
        {
            if (name.StartsWith('_') || NotMerged.Contains(name) || ignored.Contains(name) || MsiTables.All.Any(t => t.Name == name))
            {
                continue;
            }

            if (HasRows(db, name))
            {
                module.UnsupportedTables.Add(name);
            }
        }

        if (module.RowsOf(MsiTables.File).Count > 0 || db.ReadRows("_Streams", "Name").Any(r => r[0] == CabinetStream))
        {
            ExtractCabinet(db, module, scratch, tempFiles, tempDirectories);
        }

        return module;
    }

    private static void ReadTable(MsiDatabase db, TableDefinition table, List<object?[]> rows, ref int blobs, ref string? blobDirectory,
        string scratch, List<string> tempFiles, List<string> tempDirectories)
    {
        var sql = $"SELECT {string.Join(", ", table.Columns.Select(c => $"`{c.Name}`"))} FROM `{table.Name}`";
        foreach (var record in db.Query(sql))
        {
            using (record)
            {
                var row = new object?[table.Columns.Count];
                for (var i = 0; i < row.Length; i++)
                {
                    var field = i + 1;
                    row[i] = table.Columns[i].Type switch
                    {
                        ColumnType.Short or ColumnType.Long => record.GetInt32(field),
                        ColumnType.Object => record.IsNull(field) ? null : WriteBlob(record.ReadStream(field), ref blobs, ref blobDirectory, scratch, tempFiles, tempDirectories),
                        _ => record.GetString(field),
                    };
                }

                rows.Add(row);
            }
        }
    }

    private static FileInfo WriteBlob(byte[] data, ref int blobs, ref string? directory, string scratch, List<string> tempFiles, List<string> tempDirectories)
    {
        if (directory is null)
        {
            directory = NewDirectory(scratch, tempDirectories);
        }

        var file = System.IO.Path.Combine(directory, "blob" + (++blobs));
        File.WriteAllBytes(file, data);
        tempFiles.Add(file);
        return new FileInfo(file);
    }

    private static string NewDirectory(string scratch, List<string> tempDirectories)
    {
        var directory = System.IO.Path.Combine(scratch, "installo-msm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        tempDirectories.Add(directory);
        return directory;
    }

    private static void ExtractCabinet(MsiDatabase db, MergeModuleData module, string scratch, List<string> tempFiles, List<string> tempDirectories)
    {
        foreach (var record in db.Query("SELECT `Name`, `Data` FROM `_Streams`"))
        {
            using (record)
            {
                if (record.GetString(1) != CabinetStream)
                {
                    continue;
                }

                var directory = NewDirectory(scratch, tempDirectories);
                var cabinet = System.IO.Path.Combine(directory, "module.cab");
                File.WriteAllBytes(cabinet, record.ReadStream(2));
                tempFiles.Add(cabinet);
                var files = System.IO.Path.Combine(directory, "files");
                foreach (var name in CabinetExtractor.Extract(cabinet, files))
                {
                    tempFiles.Add(System.IO.Path.Combine(files, name));
                }

                tempDirectories.Add(files);
                module.CabinetDirectory = files;
                return;
            }
        }
    }

    private static bool HasRows(MsiDatabase db, string table)
    {
        try
        {
            var key = db.GetPrimaryKeys(table).FirstOrDefault();
            if (key is null)
            {
                return false;
            }

            foreach (var record in db.Query($"SELECT `{key}` FROM `{table}`"))
            {
                record.Dispose();
                return true;
            }

            return false;
        }
        catch (MsiException)
        {
            return false;
        }
    }

    private static int? ToInt(string? text) => int.TryParse(text, out var value) ? value : null;
}
