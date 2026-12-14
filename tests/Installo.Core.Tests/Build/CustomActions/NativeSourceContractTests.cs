using System.Text.RegularExpressions;
using Installo.Core.Build.CustomActions;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Tests.Build.CustomActions;

/// <summary>
/// Keeps the C# authoring side and the C++ sources in step (table and column names, action names, exports).
/// These read the source files, so they are skipped when the tests run away from the source tree.
/// </summary>
public partial class NativeSourceContractTests
{
    private static string? SourceDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "Native", "CustomActions");
            if (File.Exists(Path.Combine(candidate, "common.h")))
            {
                return candidate;
            }
        }

        return null;
    }

    [Fact]
    public void ScheduleSpecsUseTheSameTablesColumnsAndPropertyNamesAsTheTableDefinitions()
    {
        var source = SourceDirectory();
        if (source is null)
        {
            return; // no source tree next to the test binaries
        }

        var found = new Dictionary<string, (string[] Columns, string Exec, string Rollback)>();
        foreach (var file in Directory.EnumerateFiles(source, "*.cpp"))
        {
            foreach (Match m in ScheduleSpecPattern().Matches(File.ReadAllText(file)))
            {
                var columns = ColumnPattern().Matches(m.Groups["cols"].Value).Select(c => c.Groups[1].Value).ToArray();
                found[m.Groups["table"].Value] = (columns, m.Groups["exec"].Value, m.Groups["rollback"].Value);
            }
        }

        Assert.Equal(NativeTables.All.Select(t => t.Name).Order(), found.Keys.Order());
        foreach (var table in NativeTables.All)
        {
            Assert.Equal(table.Columns.Select(c => c.Name), found[table.Name].Columns);
        }

        // Property names equal the deferred action names the authoring side generates.
        var plan = NativeCustomActions.Build(
            new NativeCustomActionSpecs
            {
                FirewallRules = [new("F", "C", "r", Port: "1")],
                ServiceRights = [new("S", "C", "a")],
                UrlAcls = [new("U", "C", "http://+:1/", Account: "a")],
                ScheduledTasks = [new("T", "C", "\\a", "<Task/>")],
                JsonEdits = [new("J", "C", "f", "/a", "v")],
                XmlEdits = [new("X", "C", "f", "/a", "v")],
            },
            new FileInfo(typeof(NativeSourceContractTests).Assembly.Location));
        var actionNames = plan.Find("CustomAction")!.Rows.Select(r => (string)r[0]!).ToHashSet();
        Assert.All(found.Values, f =>
        {
            Assert.Contains(f.Exec, actionNames);
            Assert.Contains(f.Rollback, actionNames);
        });
    }

    [Fact]
    public void DefFileAndExportsListTheSameFunctionsAsTheAuthoringSide()
    {
        var source = SourceDirectory();
        if (source is null)
        {
            return;
        }

        var def = File.ReadAllLines(Path.Combine(source, "Installo.CustomActions.def"))
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("Installo_", StringComparison.Ordinal))
            .ToArray();
        var exports = ExportMacroPattern().Matches(File.ReadAllText(Path.Combine(source, "exports.cpp"))).Select(m => m.Groups[1].Value).ToArray();

        Assert.Equal(NativeCustomActions.ExportedFunctionNames.Order(), def.Order());
        Assert.Equal(NativeCustomActions.ExportedFunctionNames.Order(), exports.Order());
    }

    [Fact]
    public void NativeSourcesContainNoEmDashes()
    {
        var source = SourceDirectory();
        if (source is null)
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(source).Where(f => !f.Contains("\\bin\\") && !f.Contains("\\obj\\")))
        {
            if (Path.GetExtension(file) is ".cpp" or ".h" or ".def" or ".vcxproj" or ".ps1" or ".props")
            {
                Assert.DoesNotContain('\u2014', File.ReadAllText(file));
            }
        }
    }

    [GeneratedRegex(@"L""(?<feature>\w+)"",\s*L""(?<table>Installo\w+)"",\s*\{(?<cols>[^}]*)\},\s*L""(?<exec>\w+)"",\s*L""(?<rollback>\w+)"",", RegexOptions.Singleline)]
    private static partial Regex ScheduleSpecPattern();

    [GeneratedRegex(@"L""(\w+)""")]
    private static partial Regex ColumnPattern();

    [GeneratedRegex(@"INSTALLO_EXPORT\((Installo_\w+),")]
    private static partial Regex ExportMacroPattern();
}
