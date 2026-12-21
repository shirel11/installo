using System.Security.Cryptography;
using System.Text;
using Installo.Core.Build;
using Installo.Core.Cab;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Msi.Schema;
using Installo.Core.Validation;
using Xunit.Abstractions;

namespace Installo.Core.Tests.Build;

/// <summary>Merge modules: a small .msm is generated with msi.dll and merged into a package (nothing is installed).</summary>
public sealed class MergeModuleTests(ITestOutputHelper output) : BuildTestBase
{
    private const string FileContent = "merge module file content";

    private static string Suffix(string name) =>
        new Guid(MD5.HashData(Encoding.UTF8.GetBytes(name))).ToString("D").ToUpperInvariant().Replace('-', '_');

    private static string Braced(string name) => "{" + new Guid(MD5.HashData(Encoding.UTF8.GetBytes("c" + name))).ToString("D").ToUpperInvariant() + "}";

    /// <summary>Options for a generated module.</summary>
    private sealed class ModuleOptions
    {
        public string Version { get; init; } = "1.0.0.0";
        public string Template { get; init; } = "x64;0";
        public int ComponentAttributes { get; init; } = 256;
        public bool SequenceRows { get; init; } = true;
        public (string RequiredId, string? Version)[] Dependencies { get; init; } = [];
        public (string ExcludedId, string? Min, string? Max)[] Exclusions { get; init; } = [];
        public bool Configurable { get; init; }
        public bool SelfReg { get; init; }
        public string SharedDirectoryName { get; init; } = "shared";
        public string? BaseAction { get; init; }
        public int Language { get; init; }
        public Action<MsiDatabase>? Extra { get; init; }
    }

    private static void Insert(MsiDatabase db, TableDefinition table, params object?[] values)
    {
        var columns = string.Join(", ", table.Columns.Select(c => $"`{c.Name}`"));
        var marks = string.Join(", ", table.Columns.Select(_ => "?"));
        db.Execute($"INSERT INTO `{table.Name}` ({columns}) VALUES ({marks})", values);
    }

    private string CreateModule(string name, ModuleOptions? options = null)
    {
        options ??= new ModuleOptions();
        var s = Suffix(name);
        var moduleId = name + "." + s;
        var workDir = Path.Combine(Root, "msm-" + name);
        Directory.CreateDirectory(workDir);
        var fileKey = "hello.txt." + s;
        var source = Path.Combine(workDir, "src.bin");
        File.WriteAllText(source, FileContent);
        var cab = Path.Combine(workDir, "module.cab");
        var builder = new CabinetBuilder();
        builder.Add(source, fileKey);
        builder.Build(cab);

        var path = Path.Combine(Project, name + ".msm");
        using (var db = MsiDatabase.Create(path))
        {
            db.SetCodepage(1252);
            foreach (var table in new[] { MsiTables.Directory, MsiTables.Component, MsiTables.File, MsiTables.Registry, MsiTables.CustomAction })
            {
                db.Execute(table.ToCreateSql());
            }

            db.Execute("CREATE TABLE `ModuleSignature` (`ModuleID` CHAR(72) NOT NULL, `Language` SHORT NOT NULL, `Version` CHAR(32) NOT NULL PRIMARY KEY `ModuleID`, `Language`)");
            db.Execute("CREATE TABLE `ModuleComponents` (`Component` CHAR(72) NOT NULL, `ModuleID` CHAR(72) NOT NULL, `Language` SHORT NOT NULL PRIMARY KEY `Component`, `ModuleID`, `Language`)");
            db.Execute("CREATE TABLE `ModuleInstallExecuteSequence` (`Action` CHAR(72) NOT NULL, `Sequence` SHORT, `BaseAction` CHAR(72), `After` SHORT, `Condition` CHAR(255) PRIMARY KEY `Action`)");
            db.Execute("CREATE TABLE `ModuleDependency` (`ModuleID` CHAR(72) NOT NULL, `ModuleLanguage` SHORT NOT NULL, `RequiredID` CHAR(72) NOT NULL, `RequiredLanguage` SHORT NOT NULL, `RequiredVersion` CHAR(32) PRIMARY KEY `ModuleID`, `ModuleLanguage`, `RequiredID`, `RequiredLanguage`)");
            db.Execute("CREATE TABLE `ModuleExclusion` (`ModuleID` CHAR(72) NOT NULL, `ModuleLanguage` SHORT NOT NULL, `ExcludedID` CHAR(72) NOT NULL, `ExcludedLanguage` SHORT NOT NULL, `ExcludedMinVersion` CHAR(32), `ExcludedMaxVersion` CHAR(32) PRIMARY KEY `ModuleID`, `ModuleLanguage`, `ExcludedID`, `ExcludedLanguage`)");
            db.Execute("CREATE TABLE `ModuleSubstitution` (`Table` CHAR(32) NOT NULL, `Row` CHAR(255) NOT NULL, `Column` CHAR(32) NOT NULL, `Value` LONGCHAR PRIMARY KEY `Table`, `Row`, `Column`)");
            db.Execute("CREATE TABLE `ModuleConfiguration` (`Name` CHAR(72) NOT NULL, `Format` SHORT NOT NULL, `Type` CHAR(72), `ContextData` CHAR(0), `DefaultValue` CHAR(0), `Attributes` SHORT, `DisplayName` CHAR(72), `Description` CHAR(0), `HelpLocation` CHAR(0), `HelpKeyword` CHAR(0) PRIMARY KEY `Name`)");
            if (options.SelfReg)
            {
                db.Execute("CREATE TABLE `SelfReg` (`File_` CHAR(72) NOT NULL, `Cost` SHORT PRIMARY KEY `File_`)");
                db.Execute("INSERT INTO `SelfReg` (`File_`, `Cost`) VALUES (?, ?)", fileKey, 1);
            }

            db.Execute("INSERT INTO `ModuleSignature` (`ModuleID`, `Language`, `Version`) VALUES (?, ?, ?)", moduleId, options.Language, options.Version);
            var dirId = "ModLib." + s;
            var component = "ModComp." + s;
            Insert(db, MsiTables.Directory, "TARGETDIR", null, "SourceDir");
            Insert(db, MsiTables.Directory, "ProgramFiles64Folder", "TARGETDIR", ".");
            Insert(db, MsiTables.Directory, "MergeRedirectFolder", "TARGETDIR", ".");
            Insert(db, MsiTables.Directory, dirId, "MergeRedirectFolder", "modlib");
            Insert(db, MsiTables.Directory, "SharedDir", "MergeRedirectFolder", options.SharedDirectoryName);
            Insert(db, MsiTables.Component, component, Braced(name), dirId, options.ComponentAttributes, null, fileKey);
            Insert(db, MsiTables.File, fileKey, component, "hello.txt", FileContent.Length, null, null, 16384, 1);
            Insert(db, MsiTables.Registry, "ModReg." + s, 2, @"Software\Installo\MergeTest", name, "1", component);
            Insert(db, MsiTables.CustomAction, "ModSetProp." + s, 51, "MOD_PROP", "from-" + name, null);
            db.Execute("INSERT INTO `ModuleComponents` (`Component`, `ModuleID`, `Language`) VALUES (?, ?, ?)", component, moduleId, options.Language);
            if (options.SequenceRows)
            {
                db.Execute("INSERT INTO `ModuleInstallExecuteSequence` (`Action`, `Sequence`, `BaseAction`, `After`, `Condition`) VALUES (?, ?, ?, ?, ?)",
                    "ModSetProp." + s, null, options.BaseAction ?? "CostFinalize", 1, "NOT Installed");
                db.Execute("INSERT INTO `ModuleInstallExecuteSequence` (`Action`, `Sequence`, `BaseAction`, `After`, `Condition`) VALUES (?, ?, ?, ?, ?)",
                    "WriteRegistryValues", 5000, null, null, null);
            }

            foreach (var (required, version) in options.Dependencies)
            {
                db.Execute("INSERT INTO `ModuleDependency` (`ModuleID`, `ModuleLanguage`, `RequiredID`, `RequiredLanguage`, `RequiredVersion`) VALUES (?, ?, ?, ?, ?)", moduleId, options.Language, required, 0, version);
            }

            foreach (var (excluded, min, max) in options.Exclusions)
            {
                db.Execute("INSERT INTO `ModuleExclusion` (`ModuleID`, `ModuleLanguage`, `ExcludedID`, `ExcludedLanguage`, `ExcludedMinVersion`, `ExcludedMaxVersion`) VALUES (?, ?, ?, ?, ?, ?)", moduleId, options.Language, excluded, 0, min, max);
            }

            if (options.Configurable)
            {
                db.Execute("INSERT INTO `ModuleConfiguration` (`Name`, `Format`, `DefaultValue`, `Attributes`) VALUES (?, ?, ?, ?)", "Setting", 0, "dflt", 0);
                db.Execute("INSERT INTO `ModuleConfiguration` (`Name`, `Format`, `Attributes`) VALUES (?, ?, ?)", "Required", 0, 2);
                db.Execute("INSERT INTO `ModuleConfiguration` (`Name`, `Format`, `ContextData`, `DefaultValue`, `Attributes`) VALUES (?, ?, ?, ?, ?)", "Bits", 3, "4", "4", 0);
                db.Execute("INSERT INTO `ModuleSubstitution` (`Table`, `Row`, `Column`, `Value`) VALUES (?, ?, ?, ?)", "Registry", "ModReg." + s, "Value", "pre-[=Setting]");
                db.Execute("INSERT INTO `ModuleSubstitution` (`Table`, `Row`, `Column`, `Value`) VALUES (?, ?, ?, ?)", "Registry", "ModReg." + s, "Name", "[=Required]");
                db.Execute("INSERT INTO `ModuleSubstitution` (`Table`, `Row`, `Column`, `Value`) VALUES (?, ?, ?, ?)", "Component", "ModComp." + s, "Attributes", "[=Bits]");
            }

            options.Extra?.Invoke(db);
            db.Execute("INSERT INTO `_Streams` (`Name`, `Data`) VALUES (?, ?)", "MergeModule.CABinet", new FileInfo(cab));
            var summary = db.SummaryInfo;
            summary.Codepage = 1252;
            summary.Title = "Merge Module";
            summary.Subject = name;
            summary.Author = "Test";
            summary.Template = options.Template;
            summary.RevisionNumber = Braced("rev" + name);
            summary.PageCount = 200;
            summary.WordCount = 0;
            summary.Security = 2;
            db.Commit();
        }

        return path;
    }

    private InstalloProject WithModules(params MergeModuleSpec[] modules) =>
        NewProject(p => p with { MergeModules = modules });

    private static string Key(string name) => "hello.txt." + Suffix(name);

    // ---------------------------------------------------------------- the merge

    [Fact]
    public void Module_rows_are_merged_into_the_package()
    {
        CreateModule("Alpha");
        var msi = BuildOk(WithModules(new MergeModuleSpec("Alpha.msm"))).OutputPath!;
        var s = Suffix("Alpha");

        // Directory: the module root is INSTALLDIR; the module folder hangs below it; the standard folder is shared.
        var dirs = Query(msi, "SELECT `Directory`, `Directory_Parent`, `DefaultDir` FROM `Directory`", 3);
        Assert.Contains(dirs, r => r[0] == "ModLib." + s && r[1] == "INSTALLDIR" && r[2] == "modlib");
        Assert.Contains(dirs, r => r[0] == "SharedDir" && r[1] == "INSTALLDIR");
        Assert.Single(dirs, r => r[0] == "TARGETDIR");
        Assert.Single(dirs, r => r[0] == "ProgramFiles64Folder");
        Assert.DoesNotContain(dirs, r => r[0] == "MergeRedirectFolder");

        // Component and feature mapping.
        var component = Query(msi, "SELECT `ComponentId`, `Directory_`, `Attributes`, `KeyPath` FROM `Component` WHERE `Component` = 'ModComp." + s + "'", 4).Single();
        Assert.Equal(Braced("Alpha"), component[0]);
        Assert.Equal("ModLib." + s, component[1]);
        Assert.Equal(Key("Alpha"), component[3]);
        Assert.Equal("Main", Query(msi, "SELECT `Feature_` FROM `FeatureComponents` WHERE `Component_` = 'ModComp." + s + "'", 1).Single()[0]);

        // Registry and custom action rows keep their keys.
        Assert.Single(Query(msi, "SELECT `Registry` FROM `Registry` WHERE `Registry` = 'ModReg." + s + "'", 1));
        var action = Query(msi, "SELECT `Type`, `Source`, `Target` FROM `CustomAction` WHERE `Action` = 'ModSetProp." + s + "'", 3).Single();
        Assert.Equal("51|MOD_PROP|from-Alpha", string.Join("|", action));
    }

    [Fact]
    public void Module_file_gets_a_new_sequence_and_is_in_the_package_cabinet()
    {
        CreateModule("Alpha");
        var msi = BuildOk(WithModules(new MergeModuleSpec("Alpha.msm"))).OutputPath!;

        var files = Query(msi, "SELECT `File`, `Attributes`, `Sequence` FROM `File`", 3);
        var module = files.Single(r => r[0] == Key("Alpha"));
        Assert.Null(module[1]); // the compression bits of the module are cleared: the package cabinet decides
        var sequences = files.Select(r => int.Parse(r[2]!)).ToList();
        Assert.Equal(sequences.Count, sequences.Distinct().Count());
        Assert.Equal(sequences.Max(), int.Parse(Query(msi, "SELECT `LastSequence` FROM `Media`", 1).Single()[0]!));

        var extracted = Path.Combine(Root, "extracted");
        var cab = Path.Combine(Root, "package.cab");
        using (var db = MsiDatabase.OpenReadOnly(msi))
        {
            foreach (var record in db.Query("SELECT `Name`, `Data` FROM `_Streams`"))
            {
                using (record)
                {
                    if (record.GetString(1) == PackagePlan.CabinetStreamName)
                    {
                        File.WriteAllBytes(cab, record.ReadStream(2));
                    }
                }
            }
        }

        var names = CabinetExtractor.Extract(cab, extracted);
        Assert.Contains(Key("Alpha"), names);
        Assert.Equal(FileContent, File.ReadAllText(Path.Combine(extracted, Key("Alpha"))));
        Assert.Equal(files.Count, names.Count);
    }

    [Fact]
    public void Module_sequence_rows_become_real_sequence_rows()
    {
        CreateModule("Alpha");
        var msi = BuildOk(WithModules(new MergeModuleSpec("Alpha.msm"))).OutputPath!;
        var rows = Query(msi, "SELECT `Action`, `Condition`, `Sequence` FROM `InstallExecuteSequence`", 3);

        var custom = rows.Single(r => r[0] == "ModSetProp." + Suffix("Alpha"));
        Assert.Equal("NOT Installed", custom[1]);
        Assert.Equal("1001", custom[2]); // right after CostFinalize (1000)
        Assert.Equal("5000", rows.Single(r => r[0] == "WriteRegistryValues")[2]); // standard action keeps its standard number
        Assert.Single(rows, r => r[0] == "WriteRegistryValues");
        Assert.DoesNotContain(Query(msi, "SELECT `Action` FROM `InstallUISequence`", 1), r => r[0]!.StartsWith("ModSetProp", StringComparison.Ordinal));
    }

    [Fact]
    public void Feature_and_directory_options_are_used()
    {
        CreateModule("Alpha");
        var project = WithModules(new MergeModuleSpec("Alpha.msm", "Extra", @"shared\lib")) with
        {
            Features = [new FeatureSpec("Main", "Main", null, true, true), new FeatureSpec("Extra", "Extra", null, false, false)],
        };
        var msi = BuildOk(project).OutputPath!;
        var s = Suffix("Alpha");

        Assert.Equal("Extra", Query(msi, "SELECT `Feature_` FROM `FeatureComponents` WHERE `Component_` = 'ModComp." + s + "'", 1).Single()[0]);
        var dirs = Query(msi, "SELECT `Directory`, `Directory_Parent`, `DefaultDir` FROM `Directory`", 3);
        var lib = dirs.Single(r => r[2] == "lib");
        var shared = dirs.Single(r => r[2] == "shared" && r[0] != "SharedDir");
        Assert.Equal("INSTALLDIR", shared[1]);
        Assert.Equal(shared[0], lib[1]);
        Assert.Equal(lib[0], dirs.Single(r => r[0] == "ModLib." + s)[1]);
    }

    [Fact]
    public void Two_modules_share_identical_rows_and_get_distinct_sequences()
    {
        CreateModule("Alpha");
        CreateModule("Beta");
        var msi = BuildOk(WithModules(new MergeModuleSpec("Alpha.msm"), new MergeModuleSpec("Beta.msm"))).OutputPath!;
        var rows = Query(msi, "SELECT `Action`, `Sequence` FROM `InstallExecuteSequence`", 2);
        var a = int.Parse(rows.Single(r => r[0] == "ModSetProp." + Suffix("Alpha"))[1]!);
        var b = int.Parse(rows.Single(r => r[0] == "ModSetProp." + Suffix("Beta"))[1]!);
        Assert.NotEqual(a, b);
        Assert.All(new[] { a, b }, n => Assert.InRange(n, 1001, 1099));
        Assert.Equal(2, Query(msi, "SELECT `File` FROM `File`", 1).Count(r => r[0]!.StartsWith("hello.txt.", StringComparison.Ordinal)));
    }

    [Fact]
    public void Merging_is_deterministic()
    {
        CreateModule("Alpha");
        var project = WithModules(new MergeModuleSpec("Alpha.msm"));
        var a = Dump(BuildOk(project, "a.msi").OutputPath!);
        var b = Dump(BuildOk(project, "b.msi").OutputPath!);
        Assert.Equal(a, b);
    }

    [Fact]
    public void Scratch_files_are_removed_after_the_build()
    {
        CreateModule("Alpha");
        BuildOk(WithModules(new MergeModuleSpec("Alpha.msm")));
        var obj = Path.Combine(Root, "obj");
        Assert.Empty(Directory.EnumerateDirectories(obj, "installo-msm-*"));
    }

    [Fact]
    public void Merged_package_has_no_ice_errors()
    {
        string cub;
        try
        {
            cub = IceCubLocator.Locate();
        }
        catch (FileNotFoundException)
        {
            output.WriteLine("SKIPPED: darice.cub not found.");
            return;
        }

        CreateModule("Alpha");
        var msi = BuildOk(WithModules(new MergeModuleSpec("Alpha.msm"))).OutputPath!;
        var ice = IceValidator.Validate(msi, cub);
        foreach (var d in ice)
        {
            output.WriteLine("ICE " + d);
        }

        Assert.DoesNotContain(ice, d => d.Severity == Severity.Error);
    }

    // ---------------------------------------------------------------- diagnostics

    [Fact]
    public void Missing_or_non_module_files_are_reported()
    {
        var missing = Build(WithModules(new MergeModuleSpec("nothing.msm")));
        Assert.Contains(Errors(missing), d => d.Code == MergeModuleCodes.ModuleUnreadable);

        File.WriteAllText(Path.Combine(Project, "junk.msm"), "not a database");
        var junk = Build(WithModules(new MergeModuleSpec("junk.msm")));
        Assert.Contains(Errors(junk), d => d.Code == MergeModuleCodes.ModuleUnreadable);

        // A valid MSI that is not a module.
        var plain = BuildOk(NewProject(), "plain.msi").OutputPath!;
        File.Copy(plain, Path.Combine(Project, "plain.msm"));
        var notModule = Build(WithModules(new MergeModuleSpec("plain.msm")));
        Assert.Contains(Errors(notModule), d => d.Code == MergeModuleCodes.ModuleUnreadable && d.Message.Contains("ModuleSignature", StringComparison.Ordinal));
    }

    private static MergeModuleSpec Configured(params (string Name, string Value)[] values) =>
        new("Alpha.msm") { Configuration = new SortedDictionary<string, string>(values.ToDictionary(v => v.Name, v => v.Value), StringComparer.Ordinal) };

    [Fact]
    public void Configurable_module_gets_the_configured_values_and_defaults()
    {
        CreateModule("Alpha", new ModuleOptions { Configurable = true });
        var msi = BuildOk(WithModules(Configured(("Required", "ValueName"), ("Bits", "0")))).OutputPath!;
        var s = Suffix("Alpha");
        var registry = Query(msi, "SELECT `Name`, `Value` FROM `Registry` WHERE `Registry` = 'ModReg." + s + "'", 2).Single();
        Assert.Equal("ValueName|pre-dflt", string.Join("|", registry));

        // Bitfield: only the masked bit (4) changes; 256 (64-bit) stays.
        var attributes = Query(msi, "SELECT `Attributes` FROM `Component` WHERE `Component` = 'ModComp." + s + "'", 1).Single()[0];
        Assert.Equal("256", attributes);
        msi = BuildOk(WithModules(Configured(("Required", "Other"), ("Setting", "given"))), "second.msi").OutputPath!;
        Assert.Equal("260", Query(msi, "SELECT `Attributes` FROM `Component` WHERE `Component` = 'ModComp." + s + "'", 1).Single()[0]);
        Assert.Equal("pre-given", Query(msi, "SELECT `Value` FROM `Registry` WHERE `Registry` = 'ModReg." + s + "'", 1).Single()[0]);
    }

    [Fact]
    public void Configuration_mistakes_are_reported()
    {
        CreateModule("Alpha", new ModuleOptions { Configurable = true });
        Assert.Contains(Errors(Build(WithModules(Configured(("Required", "x"), ("Nope", "1"))))), d => d.Code == MergeModuleCodes.UnknownConfigurationItem);
        Assert.Contains(Errors(Build(WithModules(Configured()))), d => d.Code == MergeModuleCodes.InvalidConfigurationValue && d.Message.Contains("Required", StringComparison.Ordinal));
        Assert.Contains(Errors(Build(WithModules(Configured(("Required", "x"), ("Bits", "many"))))), d => d.Code == MergeModuleCodes.InvalidConfigurationValue);
    }

    [Fact]
    public void Configuration_for_a_module_that_is_not_configurable_is_an_error()
    {
        CreateModule("Alpha");
        Assert.Contains(Errors(Build(WithModules(Configured(("Setting", "x"))))), d => d.Code == MergeModuleCodes.UnknownConfigurationItem);
    }

    [Fact]
    public void Missing_dependency_is_an_error_and_a_merged_one_satisfies_it()
    {
        CreateModule("Alpha", new ModuleOptions { Dependencies = [("Beta." + Suffix("Beta"), "2.0.0.0")] });
        Assert.Contains(Errors(Build(WithModules(new MergeModuleSpec("Alpha.msm")))), d => d.Code == MergeModuleCodes.MissingDependency);

        CreateModule("Beta", new ModuleOptions { Version = "1.0.0.0" });
        Assert.Contains(Errors(Build(WithModules(new MergeModuleSpec("Alpha.msm"), new MergeModuleSpec("Beta.msm")))), d => d.Code == MergeModuleCodes.MissingDependency);

        CreateModule("Beta", new ModuleOptions { Version = "2.1.0.0" });
        BuildOk(WithModules(new MergeModuleSpec("Alpha.msm"), new MergeModuleSpec("Beta.msm")));
    }

    [Fact]
    public void Excluded_module_is_an_error()
    {
        CreateModule("Alpha", new ModuleOptions { Exclusions = [("Beta." + Suffix("Beta"), "1.0.0.0", null)] });
        CreateModule("Beta", new ModuleOptions { Version = "1.5.0.0" });
        Assert.Contains(Errors(Build(WithModules(new MergeModuleSpec("Alpha.msm"), new MergeModuleSpec("Beta.msm")))), d => d.Code == MergeModuleCodes.ExcludedModule);
        Assert.Empty(Errors(Build(WithModules(new MergeModuleSpec("Alpha.msm")))));
    }

    [Fact]
    public void Same_key_with_different_data_is_a_conflict()
    {
        CreateModule("Alpha");
        CreateModule("Beta", new ModuleOptions { SharedDirectoryName = "other" });
        var result = Build(WithModules(new MergeModuleSpec("Alpha.msm"), new MergeModuleSpec("Beta.msm")));
        Assert.Contains(Errors(result), d => d.Code == MergeModuleCodes.ConflictingRow && d.Message.Contains("SharedDir", StringComparison.Ordinal));
    }

    [Fact]
    public void Platform_and_language_mismatches_are_reported()
    {
        CreateModule("Alpha");
        var x86 = WithModules(new MergeModuleSpec("Alpha.msm")) with { Platform = Platform.X86 };
        Assert.Contains(Errors(Build(x86)), d => d.Code == MergeModuleCodes.ModuleMismatch);

        CreateModule("Beta", new ModuleOptions { Language = 1033 });
        Assert.Contains(Errors(Build(WithModules(new MergeModuleSpec("Beta.msm", Language: 1031)))), d => d.Code == MergeModuleCodes.ModuleMismatch);

        CreateModule("Gamma", new ModuleOptions { Template = "Intel;0", ComponentAttributes = 0 });
        var result = Build(WithModules(new MergeModuleSpec("Gamma.msm")));
        Assert.True(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Code == MergeModuleCodes.ModuleMismatch && d.Severity == Severity.Warning);
    }

    [Fact]
    public void Unknown_base_action_cannot_be_placed()
    {
        CreateModule("Alpha", new ModuleOptions { BaseAction = "NoSuchAction" });
        Assert.Contains(Errors(Build(WithModules(new MergeModuleSpec("Alpha.msm")))), d => d.Code == MergeModuleCodes.SequenceUnresolved);
    }

    [Fact]
    public void Tables_without_a_definition_are_refused_unless_ignored()
    {
        CreateModule("Alpha", new ModuleOptions { SelfReg = true });
        var result = Build(WithModules(new MergeModuleSpec("Alpha.msm")));
        Assert.Contains(Errors(result), d => d.Code == MergeModuleCodes.UnsupportedTable && d.Message.Contains("SelfReg", StringComparison.Ordinal));

        CreateModule("Beta", new ModuleOptions
        {
            SelfReg = true,
            Extra = db =>
            {
                db.Execute("CREATE TABLE `ModuleIgnoreTable` (`Table` CHAR(72) NOT NULL PRIMARY KEY `Table`)");
                db.Execute("INSERT INTO `ModuleIgnoreTable` (`Table`) VALUES (?)", "SelfReg");
            },
        });
        BuildOk(WithModules(new MergeModuleSpec("Beta.msm")));
    }

    [Fact]
    public void Lint_reports_custom_actions_and_machine_wide_registry_in_a_per_user_package()
    {
        CreateModule("Alpha");
        var result = Build(WithModules(new MergeModuleSpec("Alpha.msm")) with { Scope = InstallScope.PerUser, InstallDir = @"[ProgramFiles]\Test App" });
        Assert.Contains(result.Diagnostics, d => d.Code == MergeModuleCodes.ModuleCustomActions && d.Severity == Severity.Info);
        Assert.Contains(result.Diagnostics, d => d.Code == MergeModuleCodes.ModuleMachineWideInUserPackage && d.Severity == Severity.Warning);
    }
}
