using System.Globalization;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>Merge modules (<c>mergeModules:</c> in the YAML file).</summary>
/// <remarks>
/// The merge is done here, not with mergemod.dll (a Windows SDK component that may be missing). The module is read with msi.dll and its rows are
/// copied into the package: the module root (<c>TARGETDIR</c> and <c>MergeRedirectFolder</c>) becomes the chosen directory, standard folders
/// (ProgramFilesFolder and so on) are shared with the package, every <c>Feature_</c> column gets the chosen feature, and every module component
/// is added to that feature. Keys are kept as they are (they already end in the module GUID). The module files are extracted from
/// <c>MergeModule.CABinet</c> and packed into the package cabinet with new File.Sequence numbers. The Module*Sequence tables are translated into the real
/// sequence tables after the package sequences exist: standard actions keep their standard numbers, other actions are placed before or after
/// their BaseAction in the first free number. Rows with the same key and the same data are merged once; the same key with different data is an error.
/// Configurable modules get their ModuleSubstitution cells from <c>mergeModules[].configuration</c>; tables Installo has no definition for are refused with a diagnostic.
/// </remarks>
internal sealed partial class PackagePlanner
{
    private const int FileNoncompressed = 8192;
    private const int FileCompressed = 16384;

    internal static readonly HashSet<string> StandardFolderIds = new(StringComparer.Ordinal)
    {
        "ProgramFilesFolder", "ProgramFiles64Folder", "CommonFilesFolder", "CommonFiles64Folder", "SystemFolder", "System64Folder",
        "WindowsFolder", "WindowsVolume", "ProgramMenuFolder", "StartMenuFolder", "StartupFolder", "DesktopFolder", "AppDataFolder",
        "LocalAppDataFolder", "CommonAppDataFolder", "FontsFolder", "TempFolder", "SendToFolder", "TemplateFolder", "PersonalFolder",
        "FavoritesFolder", "NetHoodFolder", "PrintHoodFolder", "RecentFolder", "AdminToolsFolder", "MyPicturesFolder",
    };

    private sealed record LoadedModule(MergeModuleSpec Spec, MergeModuleData Data, string Feature, string DirectoryId)
    {
        public string Label => Data.Name;
    }

    private readonly List<LoadedModule> _mergeModules = [];
    private readonly Dictionary<string, string> _mergeDirectories = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Scratch folders created while planning (extracted merge module cabinets); the caller deletes them after the MSI was written.</summary>
    public List<string> TemporaryDirectories { get; } = [];

    private void BuildMergeModules()
    {
        if (_project.MergeModules.Count == 0)
        {
            return;
        }

        var read = new List<(MergeModuleSpec Spec, MergeModuleData Data)>();
        foreach (var spec in _project.MergeModules)
        {
            var full = Path.GetFullPath(Path.IsPathRooted(spec.File) ? spec.File : Path.Combine(_project.ProjectDirectory, spec.File));
            if (!File.Exists(full))
            {
                Report(Severity.Error, MergeModuleCodes.ModuleUnreadable, $"The merge module '{spec.File}' was not found (looked for '{full}'). Paths are relative to the YAML file.");
                continue;
            }

            var data = MergeModuleReader.Read(full, _scratchDirectory, TemporaryFiles, TemporaryDirectories, Report);
            if (data is null)
            {
                continue;
            }

            if (read.Any(r => string.Equals(r.Data.ModuleId, data.ModuleId, StringComparison.OrdinalIgnoreCase)))
            {
                Report(Severity.Error, MergeModuleCodes.ConflictingRow, $"The merge module '{data.ModuleId}' is merged twice ('{spec.File}'). Each module can be merged once.");
                continue;
            }

            _hashedFiles.Add(full);
            read.Add((spec, data));
        }

        CheckModuleRelations(read);
        foreach (var (spec, data) in read)
        {
            if (!ValidateModule(spec, data))
            {
                continue;
            }

            var module = new LoadedModule(spec, data, spec.Feature ?? _features[0].Id, ResolveMergeDirectory(spec.Directory));
            _mergeModules.Add(module);
            MergeModule(module);
        }
    }

    /// <summary>Dependencies and exclusions between the modules of this project (ModuleDependency, ModuleExclusion).</summary>
    private void CheckModuleRelations(List<(MergeModuleSpec Spec, MergeModuleData Data)> modules)
    {
        foreach (var (_, data) in modules)
        {
            foreach (var dependency in data.Dependencies)
            {
                var required = modules.Select(m => m.Data).FirstOrDefault(o =>
                    !ReferenceEquals(o, data) && string.Equals(o.ModuleId, dependency.RequiredId, StringComparison.OrdinalIgnoreCase));
                if (required is null)
                {
                    Report(Severity.Error, MergeModuleCodes.MissingDependency,
                        $"The merge module '{data.Name}' needs the module '{dependency.RequiredId}'" +
                        (string.IsNullOrEmpty(dependency.RequiredVersion) ? "" : $" (version {dependency.RequiredVersion} or later)") +
                        ", which is not merged. Add it to 'mergeModules'.");
                }
                else if (CompareVersions(required.Version, dependency.RequiredVersion) < 0)
                {
                    Report(Severity.Error, MergeModuleCodes.MissingDependency,
                        $"The merge module '{data.Name}' needs '{dependency.RequiredId}' version {dependency.RequiredVersion} or later, but the merged module is version {required.Version}.");
                }
            }

            foreach (var exclusion in data.Exclusions)
            {
                var excluded = modules.Select(m => m.Data).FirstOrDefault(o =>
                    !ReferenceEquals(o, data) && string.Equals(o.ModuleId, exclusion.ExcludedId, StringComparison.OrdinalIgnoreCase)
                    && (string.IsNullOrEmpty(exclusion.MinVersion) || CompareVersions(o.Version, exclusion.MinVersion) >= 0)
                    && (string.IsNullOrEmpty(exclusion.MaxVersion) || CompareVersions(o.Version, exclusion.MaxVersion) <= 0));
                if (excluded is not null)
                {
                    Report(Severity.Error, MergeModuleCodes.ExcludedModule,
                        $"The merge module '{data.Name}' cannot be used together with '{excluded.ModuleId}' (version {excluded.Version}). Remove one of them from 'mergeModules'.");
                }
            }
        }
    }

    /// <summary>Compares two dotted versions; 0 when either cannot be read.</summary>
    private static int CompareVersions(string? actual, string? wanted) =>
        Version.TryParse(actual, out var a) && Version.TryParse(wanted, out var w) ? a.CompareTo(w) : 0;

    /// <summary>Checks one module against the package. Returns false when it must not be merged.</summary>
    private bool ValidateModule(MergeModuleSpec spec, MergeModuleData data)
    {
        var name = data.Name;
        var errors = !ApplyConfiguration(spec, data);

        if (data.UnsupportedTables.Count > 0)
        {
            Report(Severity.Error, MergeModuleCodes.UnsupportedTable,
                $"The merge module '{name}' has rows in table(s) that Installo cannot merge: {string.Join(", ", data.UnsupportedTables)}. List a table in ModuleIgnoreTable only when it is meant to stay out of the package.");
            errors = true;
        }

        if (spec.Language != 0 && data.Language != 0 && spec.Language != data.Language)
        {
            Report(Severity.Error, MergeModuleCodes.ModuleMismatch,
                $"The merge module '{name}' has language {data.Language}, but 'mergeModules[].language' asks for {spec.Language}.");
            errors = true;
        }

        if (data.Is64Bit && !Is64Bit)
        {
            Report(Severity.Error, MergeModuleCodes.ModuleMismatch,
                $"The merge module '{name}' is a 64-bit module ({data.Platform}) but the package is 32-bit. Set 'platform' to x64 or use the 32-bit module.");
            errors = true;
        }
        else if (!data.Is64Bit && Is64Bit && data.Platform is not null)
        {
            Report(Severity.Warning, MergeModuleCodes.ModuleMismatch,
                $"The merge module '{name}' is a 32-bit module ({data.Platform}) in a 64-bit package: its components are installed as 32-bit components.");
        }

        var files = data.RowsOf(MsiTables.File);
        if (files.Count > 0)
        {
            if (data.CabinetDirectory is null)
            {
                Report(Severity.Error, MergeModuleCodes.ModuleCabinet, $"The merge module '{name}' lists files but has no MergeModule.CABinet stream, so its files cannot be packed.");
                errors = true;
            }
            else
            {
                foreach (var row in files)
                {
                    var key = (string)row[0]!;
                    if (!File.Exists(Path.Combine(data.CabinetDirectory, key)))
                    {
                        Report(Severity.Error, MergeModuleCodes.ModuleCabinet, $"The cabinet of the merge module '{name}' does not contain the file '{key}'.");
                        errors = true;
                    }
                }
            }
        }

        if (data.Language != 0 && data.Language != _project.Product.Language)
        {
            Report(Severity.Info, MergeModuleCodes.ModuleLanguageDiffers, $"The merge module '{name}' has language {data.Language}; the product language is {_project.Product.Language}.");
        }

        var customActions = data.RowsOf(MsiTables.CustomAction).Count;
        if (customActions > 0)
        {
            Report(Severity.Info, MergeModuleCodes.ModuleCustomActions,
                $"The merge module '{name}' adds {customActions} custom action(s) that run code during install. Review them before you ship the package.");
        }

        if (_project.Scope == InstallScope.PerUser && data.RowsOf(MsiTables.Registry).Any(r => r[1] is 2))
        {
            Report(Severity.Warning, MergeModuleCodes.ModuleMachineWideInUserPackage,
                $"The merge module '{name}' writes to HKEY_LOCAL_MACHINE, which needs administrator rights, but the package is per-user.");
        }

        return !errors;
    }

    /// <summary>
    /// Applies <c>mergeModules[].configuration</c> to a configurable module: every ModuleSubstitution cell gets its value with each
    /// <c>[=Item]</c> replaced by the item value (or its DefaultValue). A bitfield item that is the whole value changes only the bits of its mask.
    /// Returns false after reporting an error.
    /// </summary>
    private bool ApplyConfiguration(MergeModuleSpec spec, MergeModuleData data)
    {
        var name = data.Name;
        var ok = true;
        void Fail(string code, string message)
        {
            Report(Severity.Error, code, message);
            ok = false;
        }

        var items = data.Configuration.ToDictionary(c => c.Name, StringComparer.Ordinal);
        foreach (var key in spec.Configuration.Keys.Where(k => !items.ContainsKey(k)))
        {
            Fail(MergeModuleCodes.UnknownConfigurationItem, items.Count == 0
                ? $"'mergeModules[].configuration' sets '{key}', but the merge module '{name}' is not configurable."
                : $"The merge module '{name}' has no configuration item '{key}'. Its items: {string.Join(", ", items.Keys.Order(StringComparer.Ordinal))}.");
        }

        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var item in items.Values)
        {
            var value = spec.Configuration.TryGetValue(item.Name, out var given) ? given : item.DefaultValue;
            if (string.IsNullOrEmpty(value) && (item.Attributes & 2) != 0)
            {
                Fail(MergeModuleCodes.InvalidConfigurationValue, $"The configuration item '{item.Name}' of the merge module '{name}' needs a value: set it in 'mergeModules[].configuration'.");
            }
            else if (item.Format is 2 or 3 && !string.IsNullOrEmpty(value) && !int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            {
                Fail(MergeModuleCodes.InvalidConfigurationValue, $"The configuration item '{item.Name}' of the merge module '{name}' is a number, not '{value}'.");
            }

            values[item.Name] = value;
        }

        if (!ok)
        {
            return false;
        }

        foreach (var substitution in data.Substitutions)
        {
            var (table, rows) = data.Tables.FirstOrDefault(t => t.Table.Name == substitution.Table);
            var keys = table is null ? [] : Enumerable.Range(0, table.Columns.Count).Where(i => table.Columns[i].PrimaryKey).ToList();
            var row = rows?.FirstOrDefault(r => string.Join(";", keys.Select(i => Convert.ToString(r[i], CultureInfo.InvariantCulture))) == substitution.Row);
            var column = table is null ? -1 : Column(table, substitution.Column);
            if (table is null || row is null || column < 0)
            {
                Fail(MergeModuleCodes.ConfigurableModule,
                    $"The merge module '{name}' configures {substitution.Table}.{substitution.Column} of row '{substitution.Row}', which Installo cannot find among the rows it merges.");
                continue;
            }

            var text = substitution.Value ?? "";
            object? result;
            var bitfield = items.Values.FirstOrDefault(i => i.Format == 3 && text == "[=" + i.Name + "]");
            if (bitfield is not null)
            {
                var mask = int.TryParse(bitfield.ContextData, NumberStyles.Integer, CultureInfo.InvariantCulture, out var m) ? m : -1;
                var bits = int.TryParse(values[bitfield.Name], NumberStyles.Integer, CultureInfo.InvariantCulture, out var b) ? b : 0;
                result = ((row[column] as int? ?? 0) & ~mask) | (bits & mask);
            }
            else
            {
                var unknown = ConfigurationReference().Matches(text).Select(m => m.Groups[1].Value).FirstOrDefault(n => !values.ContainsKey(n));
                if (unknown is not null)
                {
                    Fail(MergeModuleCodes.InvalidConfigurationValue, $"A ModuleSubstitution value of the merge module '{name}' refers to '[={unknown}]', which is not a configuration item.");
                    continue;
                }

                var replaced = ConfigurationReference().Replace(text, m => values[m.Groups[1].Value] ?? "");
                if (table.Columns[column].Type is ColumnType.Short or ColumnType.Long)
                {
                    if (replaced.Length == 0)
                    {
                        result = null;
                    }
                    else if (int.TryParse(replaced, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
                    {
                        result = number;
                    }
                    else
                    {
                        Fail(MergeModuleCodes.InvalidConfigurationValue, $"{substitution.Table}.{substitution.Column} of the merge module '{name}' is a number, but the configuration gives '{replaced}'.");
                        continue;
                    }
                }
                else
                {
                    result = replaced.Length == 0 ? null : replaced;
                }
            }

            if (result is null && !table.Columns[column].Nullable)
            {
                Fail(MergeModuleCodes.InvalidConfigurationValue, $"{substitution.Table}.{substitution.Column} of the merge module '{name}' cannot be empty; give the configuration item a value.");
                continue;
            }

            row[column] = result;
        }

        return ok;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\[=([^\]]+)\]")]
    private static partial System.Text.RegularExpressions.Regex ConfigurationReference();

    /// <summary>Directory id for the module root: INSTALLDIR, or a folder below it (created when no file set already made it).</summary>
    private string ResolveMergeDirectory(string? directory)
    {
        if (directory is null || string.Equals(directory, MergeModuleSpec.InstallDirectory, StringComparison.OrdinalIgnoreCase))
        {
            return "INSTALLDIR";
        }

        var parent = "INSTALLDIR";
        var path = "";
        foreach (var segment in Names.NormalizeRelative(directory).Split('\\'))
        {
            path = path.Length == 0 ? segment : path + "\\" + segment;
            if (_dirsByPath.TryGetValue(path, out var node))
            {
                parent = node.Id;
            }
            else if (_mergeDirectories.TryGetValue(path, out var known))
            {
                parent = known;
            }
            else
            {
                var id = Claim(_dirIds, "dir_mm_" + path.Replace('\\', '_'));
                _rows.Add(MsiTables.Directory, id, parent, Fit(new ShortNameGenerator().Add(segment), 255, $"The folder name '{segment}'"));
                _mergeDirectories[path] = id;
                parent = id;
            }
        }

        return parent;
    }

    private static bool IsModuleRoot(string? id) =>
        string.Equals(id, "TARGETDIR", StringComparison.OrdinalIgnoreCase) || string.Equals(id, "MergeRedirectFolder", StringComparison.OrdinalIgnoreCase);

    private void MergeModule(LoadedModule module)
    {
        var data = module.Data;

        foreach (var row in data.RowsOf(MsiTables.Directory))
        {
            MergeDirectory(module, row);
        }

        foreach (var (table, rows) in data.Tables)
        {
            if (table.Name is "Directory" or "Property" or "File")
            {
                continue;
            }

            foreach (var row in rows)
            {
                MergeRow(module, table, Retarget(module, table, row));
            }
        }

        MergeFiles(module);

        var components = data.RowsOf(MsiTables.Component).Select(r => (string)r[0]!).ToList();
        foreach (var component in components.Concat(data.ModuleComponents.Where(c => components.Contains(c))).Distinct(StringComparer.Ordinal))
        {
            MergeRow(module, MsiTables.FeatureComponents, [module.Feature, component]);
        }
    }

    private void MergeDirectory(LoadedModule module, object?[] row)
    {
        var id = (string)row[0]!;
        var parent = row[1] as string;
        if (IsModuleRoot(id))
        {
            return;
        }

        if (StandardFolderIds.Contains(id) && (parent is null || IsModuleRoot(parent)))
        {
            EnsureStandardFolder(id);
            return;
        }

        _dirIds.Add(id);
        MergeRow(module, MsiTables.Directory, [id, parent is null || IsModuleRoot(parent) ? module.DirectoryId : parent, row[2]]);
    }

    /// <summary>Points the module root at the chosen directory and gives Feature_ columns the chosen feature.</summary>
    private object?[] Retarget(LoadedModule module, TableDefinition table, object?[] row)
    {
        var result = (object?[])row.Clone();
        for (var i = 0; i < table.Columns.Count; i++)
        {
            var column = table.Columns[i];
            if (result[i] is not string text)
            {
                continue;
            }

            if (column.Name is "Directory_" or "DirProperty")
            {
                if (IsModuleRoot(text))
                {
                    result[i] = module.DirectoryId;
                }
                else if (StandardFolderIds.Contains(text))
                {
                    EnsureStandardFolder(text);
                }
            }
            else if (column.Name == "Feature_" && column.KeyTable == "Feature")
            {
                result[i] = module.Feature;
            }
            else if (column.Category is not ColumnCategory.Identifier && text.Contains("[MergeRedirectFolder]", StringComparison.Ordinal))
            {
                // The redirected module root is not a directory of the package: its property is the chosen folder.
                result[i] = text.Replace("[MergeRedirectFolder]", "[" + module.DirectoryId + "]", StringComparison.Ordinal);
            }
        }

        if (table.Name == MsiTables.Component.Name)
        {
            _componentIds.Add((string)row[0]!);
        }
        else if (table.Columns[0].PrimaryKey && row[0] is string key)
        {
            _otherIds.Add(key);
        }

        return result;
    }

    /// <summary>Adds the module files: re-numbers File.Sequence and packs each file into the package cabinet.</summary>
    private void MergeFiles(LoadedModule module)
    {
        var sequenceColumn = Column(MsiTables.File, "Sequence");
        var attributesColumn = Column(MsiTables.File, "Attributes");
        var ordered = module.Data.RowsOf(MsiTables.File)
            .OrderBy(r => r[sequenceColumn] as int? ?? 0)
            .ThenBy(r => (string)r[0]!, StringComparer.Ordinal);
        foreach (var source in ordered)
        {
            var key = (string)source[0]!;
            if (!_fileKeys.Add(key))
            {
                Report(Severity.Error, MergeModuleCodes.ConflictingRow, $"The file key '{key}' of the merge module '{module.Label}' is already used by the package or another module.");
                continue;
            }

            var row = (object?[])source.Clone();
            row[sequenceColumn] = AllocateSequence(key);
            var attributes = (row[attributesColumn] as int? ?? 0) & ~(FileNoncompressed | FileCompressed);
            row[attributesColumn] = attributes == 0 ? null : attributes;
            _cabinetFiles.Add(new CabEntry(Path.Combine(module.Data.CabinetDirectory!, key), key));
            MergeRow(module, MsiTables.File, row);
        }
    }

    private static int Column(TableDefinition table, string name) =>
        table.Columns.ToList().FindIndex(c => c.Name == name);

    /// <summary>Adds a row, or accepts it when the same row is already there. Same key with other data is an error.</summary>
    private void MergeRow(LoadedModule module, TableDefinition table, object?[] row)
    {
        var existing = _rows.FindByKey(table, row);
        if (existing is not null)
        {
            if (!SameRow(existing, row))
            {
                var key = string.Join(", ", table.Columns.Select((c, i) => (c, i)).Where(x => x.c.PrimaryKey).Select(x => row[x.i] ?? "(null)"));
                Report(Severity.Error, MergeModuleCodes.ConflictingRow,
                    $"The merge module '{module.Label}' has a row in table {table.Name} with key '{key}' that already exists in the package with different data.");
            }

            return;
        }

        try
        {
            _rows.Add(table, row);
        }
        catch (InvalidOperationException ex)
        {
            Report(Severity.Error, MergeModuleCodes.UnsupportedTable, $"A row of table {table.Name} in the merge module '{module.Label}' is not valid: {ex.Message}");
        }
    }

    private static bool SameRow(object?[] a, object?[] b)
    {
        for (var i = 0; i < a.Length; i++)
        {
            var x = a[i] is string { Length: 0 } ? null : a[i];
            var y = b[i] is string { Length: 0 } ? null : b[i];
            var same = (x, y) switch
            {
                (null, null) => true,
                (FileInfo f, FileInfo g) => File.ReadAllBytes(f.FullName).AsSpan().SequenceEqual(File.ReadAllBytes(g.FullName)),
                (string s, string t) => string.Equals(s, t, StringComparison.Ordinal),
                (int m, int n) => m == n,
                _ => false,
            };
            if (!same)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Merge module properties are added after the package properties and never replace one the package already has.</summary>
    private void MergeModuleProperties()
    {
        foreach (var module in _mergeModules)
        {
            foreach (var row in module.Data.RowsOf(MsiTables.Property))
            {
                var existing = _rows.FindByKey(MsiTables.Property, row);
                if (existing is null)
                {
                    MergeRow(module, MsiTables.Property, row);
                }
                else if (!SameRow(existing, row))
                {
                    Report(Severity.Warning, MergeModuleCodes.PropertyKept,
                        $"The merge module '{module.Label}' sets property '{row[0]}' to a different value than the package; the package value is kept.");
                }
            }
        }
    }

    /// <summary>Translates the Module*Sequence rows into the real sequence tables. Runs after the package sequences are built.</summary>
    private void MergeModuleSequences()
    {
        if (_mergeModules.Count == 0)
        {
            return;
        }

        foreach (var table in new[] { MsiTables.InstallExecuteSequence, MsiTables.InstallUISequence, MsiTables.AdminExecuteSequence, MsiTables.AdminUISequence, MsiTables.AdvtExecuteSequence })
        {
            if (_mergeModules.All(m => !m.Data.Sequences.ContainsKey(table.Name)))
            {
                continue;
            }

            var standard = StandardActions.ForTable(table.Name)!;
            var present = _rows.Rows(table).Select(r => (string)r[0]!).ToHashSet(StringComparer.Ordinal);
            var numbers = _rows.Rows(table).Where(r => r[2] is int).ToDictionary(r => (string)r[0]!, r => (int)r[2]!, StringComparer.Ordinal);
            var original = numbers.Values.ToList();
            var taken = numbers.Values.ToHashSet();
            foreach (var module in _mergeModules)
            {
                if (module.Data.Sequences.TryGetValue(table.Name, out var rows))
                {
                    PlaceActions(module, table, rows, standard, present, numbers, original, taken);
                }
            }
        }
    }

    private void PlaceActions(LoadedModule module, TableDefinition table, List<ModuleSequenceRow> rows, IReadOnlyList<StandardAction> standard,
        HashSet<string> present, Dictionary<string, int> numbers, List<int> original, HashSet<int> taken)
    {
        void Place(ModuleSequenceRow row, string? condition, int number)
        {
            present.Add(row.Action);
            numbers[row.Action] = number;
            taken.Add(number);
            _rows.Add(table, row.Action, condition, number);
        }

        var pending = new List<ModuleSequenceRow>();
        foreach (var row in rows)
        {
            var known = standard.FirstOrDefault(a => a.Name == row.Action);
            if (present.Contains(row.Action))
            {
                if (known is null)
                {
                    Report(Severity.Error, MergeModuleCodes.SequenceUnresolved,
                        $"The merge module '{module.Label}' adds the action '{row.Action}' to {table.Name}, which already contains an action with that name.");
                }

                continue;
            }

            if (known is not null)
            {
                Place(row, row.Condition ?? known.Condition, known.Sequence);
            }
            else if (row.BaseAction is null && row.Sequence is { } fixedNumber)
            {
                if (taken.Contains(fixedNumber))
                {
                    Report(Severity.Error, MergeModuleCodes.SequenceUnresolved,
                        $"The action '{row.Action}' of the merge module '{module.Label}' asks for sequence number {fixedNumber} in {table.Name}, which is already used. Give it a BaseAction instead.");
                }
                else
                {
                    Place(row, row.Condition, fixedNumber);
                }
            }
            else
            {
                pending.Add(row);
            }
        }

        var progress = true;
        while (pending.Count > 0 && progress)
        {
            progress = false;
            foreach (var row in pending.ToList())
            {
                var baseNumber = row.BaseAction is null ? (int?)null
                    : numbers.TryGetValue(row.BaseAction, out var n) ? n
                    : standard.FirstOrDefault(a => a.Name == row.BaseAction)?.Sequence;
                if (baseNumber is not { } b)
                {
                    continue;
                }

                pending.Remove(row);
                progress = true;
                var after = row.After != 0;
                var number = b;
                do
                {
                    number += after ? 1 : -1;
                }
                while (taken.Contains(number));

                var limit = after
                    ? original.Where(x => x > b).DefaultIfEmpty(int.MaxValue).Min()
                    : original.Where(x => x < b).DefaultIfEmpty(int.MinValue).Max();
                if (after ? number >= limit : number <= limit)
                {
                    Report(Severity.Error, MergeModuleCodes.SequenceUnresolved,
                        $"There is no free sequence number {(after ? "after" : "before")} '{row.BaseAction}' in {table.Name} for the action '{row.Action}' of the merge module '{module.Label}'.");
                    continue;
                }

                Place(row, row.Condition, number);
            }
        }

        foreach (var row in pending)
        {
            Report(Severity.Error, MergeModuleCodes.SequenceUnresolved,
                row.BaseAction is null
                    ? $"The action '{row.Action}' of the merge module '{module.Label}' has neither a Sequence nor a BaseAction in {table.Name}."
                    : $"The BaseAction '{row.BaseAction}' of the action '{row.Action}' of the merge module '{module.Label}' is not in {table.Name}.");
        }
    }
}
