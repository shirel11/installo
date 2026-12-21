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
                Certificates =
                [
                    new("K", "C", "Root", false, "a.cer", Convert.ToBase64String([1, 2, 3])),
                    new("L", "C", "My", true, "b.pfx", Convert.ToBase64String([1, 2, 3]), "CERT_PASSWORD", CurrentUser: true),
                ],
                IisItems = [new IisItemSpec("I", "C", IisItemKind.Site, "s") { PhysicalPath = "x", Bindings = "http|*|80||||0" }],
                Drivers = [new DriverRowSpec("D", "C", "[#f]", "d.inf", "", "{8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93}")],
                SqlScripts =
                [
                    new SqlScriptRowSpec("Q", "C", 1, "c", "s", "d")
                    {
                        Phases = ["install", "uninstall"],
                        BinaryName = "B",
                        ScriptFile = new FileInfo(typeof(NativeSourceContractTests).Assembly.Location),
                    },
                ],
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

    [Fact]
    public void FirewallRemovesOnlyItsOwnRuleEvenWhenAForeignRuleHasTheSameName()
    {
        var source = SourceDirectory();
        if (source is null)
        {
            return;
        }

        var text = File.ReadAllText(Path.Combine(source, "firewall.cpp"));
        Assert.Contains("UniqueTempName", text);   // our rule is renamed (put_Name on our own object) before Remove by name
        Assert.Contains("put_Name(Bstr(target))", text);
        Assert.DoesNotContain("the package rule is left in place", text);
        Assert.DoesNotContain("it is left in place", text);
    }

    [Fact]
    public void InstallSettingsAreSavedByTheDeferredActionAndRolledBackNotSavedByTheCommitAction()
    {
        var source = SourceDirectory();
        if (source is null)
        {
            return;
        }

        var text = File.ReadAllText(Path.Combine(source, "common.cpp"));
        var commit = text[text.IndexOf("UINT Commit(MSIHANDLE h)", StringComparison.Ordinal)..];
        Assert.DoesNotContain("propstore::Write", commit);          // a commit action does not run when rollback is disabled
        Assert.Contains("SaveValues(record)", text);                 // RunExecute writes the store itself
        Assert.Contains("propstore::Purge(it->Get(L\"ProductCode\"))", text);   // RunRollback deletes it on rollback of a first install
        Assert.Contains("AuthoredDefault", text);                    // minor upgrade: gaps are filled from the Property table, not the live value
        Assert.DoesNotContain("record.Set(L\"D.\" + name, GetProperty", text);
    }

    [Fact]
    public void EnvironmentReferencesAreNotResolvedLiveByTheNativeActions()
    {
        var source = SourceDirectory();
        if (source is null)
        {
            return;
        }

        var text = File.ReadAllText(Path.Combine(source, "common.cpp"));
        var start = text.IndexOf("bool IsFileKeyReference", StringComparison.Ordinal);
        var body = text[start..text.IndexOf('}', text.IndexOf("return IsPropertyName", start, StringComparison.Ordinal))];
        Assert.DoesNotContain("L'%'", body);
    }

    [Fact]
    public void ExpandedAndPathColumnsMatchTheNativeKinds()
    {
        var source = SourceDirectory();
        if (source is null)
        {
            return;
        }

        var text = File.ReadAllText(Path.Combine(source, "common.cpp"));
        var start = text.IndexOf("ColumnKind KindOf", StringComparison.Ordinal);
        var body = text[start..text.IndexOf("IsFileKeyReference", start, StringComparison.Ordinal)];
        var expanded = ColumnPattern().Matches(body[..body.IndexOf("ColumnKind::Value", StringComparison.Ordinal)]).Select(m => m.Groups[1].Value);
        var paths = ColumnPattern().Matches(body[body.IndexOf("ColumnKind::Value", StringComparison.Ordinal)..]).Select(m => m.Groups[1].Value)
            .Where(n => n is "File" or "Program");

        Assert.Equal(NativeCustomActions.ExpandedColumns.Order(), expanded.Order());
        Assert.Equal(NativeCustomActions.PathColumns.Order(), paths.Order());
    }

    [Fact]
    public void SecurityMeasuresAreInTheSources()
    {
        var source = SourceDirectory();
        if (source is null)
        {
            return;
        }

        string Read(string name) => File.ReadAllText(Path.Combine(source, name));

        // L2: rules of the package carry the grouping "Installo <ProductCode>" and only those are touched.
        Assert.Contains("put_Grouping", Read("firewall.cpp"));
        Assert.Contains("L\"Installo \" + r.Require(L\"ProductCode\")", Read("firewall.cpp"));
        // L4: tasks are registered with SYSTEM and Administrators only.
        Assert.Contains("D:P(A;;FA;;;SY)(A;;FA;;;BA)", Read("scheduledtask.cpp"));
        // M5: the rollback journal folder has a protected DACL.
        Assert.Contains("D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)", Read("common.cpp"));
        // H1: config edits go through a verified handle, never through path based copies.
        foreach (var file in new[] { "jsonedit.cpp", "xmledit.cpp" })
        {
            Assert.DoesNotContain("CopyFileW", Read(file));
            Assert.Contains("VerifiedFile", Read(file));
        }

        // L5: MSXML hardening.
        var xml = Read("xmledit.cpp");
        foreach (var option in new[] { "ProhibitDTD", "AllowDocumentFunction", "AllowXsltScript", "MaxElementDepth", "put_resolveExternals(VARIANT_FALSE)", "put_validateOnParse(VARIANT_FALSE)" })
        {
            Assert.Contains(option, xml);
        }
    }

    [GeneratedRegex(@"L""(?<feature>\w+)"",\s*L""(?<table>Installo\w+)"",\s*\{(?<cols>[^}]*)\},\s*L""(?<exec>\w+)"",\s*L""(?<rollback>\w+)"",", RegexOptions.Singleline)]
    private static partial Regex ScheduleSpecPattern();

    [GeneratedRegex(@"L""(\w+)""")]
    private static partial Regex ColumnPattern();

    [GeneratedRegex(@"INSTALLO_EXPORT\((Installo_\w+),")]
    private static partial Regex ExportMacroPattern();
}
