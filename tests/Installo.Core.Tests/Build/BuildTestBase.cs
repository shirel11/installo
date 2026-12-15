using System.Security.Cryptography;
using System.Text;
using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Tests.Build;

/// <summary>Shared helpers: a temp project folder with a few files, project factory, and MSI readers.</summary>
public abstract class BuildTestBase : IDisposable
{
    protected static readonly Guid UpgradeCode = Guid.Parse("8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93");

    protected BuildTestBase()
    {
        Root = Path.Combine(Path.GetTempPath(), "installo-build-tests-" + Guid.NewGuid().ToString("N"));
        Project = Path.Combine(Root, "proj");
        Directory.CreateDirectory(Project);

        var app = Path.Combine(Project, "app");
        Directory.CreateDirectory(Path.Combine(app, "data", "deep"));
        File.Copy(Path.Combine(Environment.SystemDirectory, "hostname.exe"), Path.Combine(app, "Tool.exe"));
        File.WriteAllText(Path.Combine(app, "readme.txt"), "hello");
        File.WriteAllText(Path.Combine(app, "debug.pdb"), "symbols");
        File.WriteAllText(Path.Combine(app, "data", "config.json"), "{}");
        File.WriteAllText(Path.Combine(app, "data", "deep", "inner.txt"), "inner");
    }

    protected string Root { get; }

    /// <summary>Folder that plays the role of the YAML file's folder.</summary>
    protected string Project { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, true);
        }
        catch (IOException)
        {
        }
    }

    protected InstalloProject NewProject(Func<InstalloProject, InstalloProject>? change = null)
    {
        var project = new InstalloProject(
            InstalloProject.CurrentSchemaVersion,
            new ProductInfo("Test App", "Test Co", new MsiVersion(1, 2, 3), UpgradeCode, "A test product"),
            Platform.X64,
            InstallScope.PerMachine,
            InstalloProject.DefaultInstallDir,
            [new FileSet("app", "", ["*.pdb"])],
            [],
            [],
            [],
            [],
            [new FeatureSpec("Main", "Main", null, true, true)],
            new UpgradeSpec(),
            new Dictionary<string, string>(),
            Project)
        {
            Ui = new UiSpec(UiStyle.Classic),
        };
        return change is null ? project : change(project);
    }

    protected BuildResult Build(InstalloProject project, string name = "out.msi")
    {
        var output = Path.Combine(Root, "out", name);
        return MsiBuilder.Build(project, new BuildOptions(output, Path.Combine(Root, "obj")));
    }

    protected BuildResult BuildOk(InstalloProject project, string name = "out.msi")
    {
        var result = Build(project, name);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        return result;
    }

    protected static Diagnostic[] Errors(BuildResult result) => result.Diagnostics.Where(d => d.Severity == Severity.Error).ToArray();

    protected static List<string?[]> Query(string msi, string sql, int columns)
    {
        using var db = MsiDatabase.OpenReadOnly(msi);
        var rows = new List<string?[]>();
        foreach (var record in db.Query(sql))
        {
            using (record)
            {
                rows.Add(Enumerable.Range(1, columns).Select(record.GetString).ToArray());
            }
        }

        return rows;
    }

    protected static bool MsiHasTable(string msi, string table)
    {
        using var db = MsiDatabase.OpenReadOnly(msi);
        return db.TableExists(table);
    }

    protected static Dictionary<string, string> Properties(string msi) =>
        Query(msi, "SELECT `Property`, `Value` FROM `Property`", 2).ToDictionary(r => r[0]!, r => r[1]!);

    protected static string Rowsets(string msi, string table, string columns) =>
        string.Join("\n", Query(msi, $"SELECT {columns} FROM `{table}`", columns.Split(',').Length).Select(r => string.Join("|", r.Select(c => c ?? "~"))));

    /// <summary>Every standard table in the MSI plus a hash of every stream, as text, for equality checks.</summary>
    protected static string Dump(string msi)
    {
        var sb = new StringBuilder();
        using var db = MsiDatabase.OpenReadOnly(msi);
        foreach (var table in MsiTables.All.Prepend(MsiTables.Validation))
        {
            if (!db.TableExists(table.Name))
            {
                continue;
            }

            sb.AppendLine("== " + table.Name);
            var columns = string.Join(", ", table.Columns.Where(c => c.Type != ColumnType.Object).Select(c => $"`{c.Name}`"));
            var count = table.Columns.Count(c => c.Type != ColumnType.Object);
            foreach (var record in db.Query($"SELECT {columns} FROM `{table.Name}`"))
            {
                using (record)
                {
                    sb.AppendLine(string.Join("|", Enumerable.Range(1, count).Select(i => record.GetString(i) ?? "~")));
                }
            }
        }

        sb.AppendLine("== _Streams");
        foreach (var record in db.Query("SELECT `Name`, `Data` FROM `_Streams`"))
        {
            using (record)
            {
                sb.AppendLine(record.GetString(1) + "|" + Convert.ToHexString(SHA256.HashData(record.ReadStream(2))));
            }
        }

        return sb.ToString();
    }

    /// <summary>Asserts two MSIs have identical <see cref="Dump"/> output and, on a difference, reports the first differing line with context.</summary>
    protected static void AssertSameDump(string expectedMsi, string actualMsi)
    {
        var a = Dump(expectedMsi).Split('\n');
        var b = Dump(actualMsi).Split('\n');
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            var left = i < a.Length ? a[i].TrimEnd('\r') : "<end>";
            var right = i < b.Length ? b[i].TrimEnd('\r') : "<end>";
            if (left == right)
            {
                continue;
            }

            var table = a.Take(i + 1).LastOrDefault(l => l.StartsWith("== ", StringComparison.Ordinal)) ?? "?";
            Assert.Fail($"MSI dumps differ at line {i + 1} (section '{table.TrimEnd('\r')}'):{Environment.NewLine}  first : {left}{Environment.NewLine}  second: {right}");
        }
    }

    protected static (string? Version, string? Language) SystemExeVersion() =>
        FileInfoReader.GetFileVersion(Path.Combine(Environment.SystemDirectory, "hostname.exe"));
}
