using System.Globalization;
using System.Text;
using Installo.Core.Msi;
using Installo.Core.Pipeline;
using Installo.Core.Tests.Samples;

namespace Installo.Core.Tests.Golden;

/// <summary>
/// Golden tests (PLAN.md section 11): the MSI tables of small samples are compared with a stored text snapshot.
/// Rows are sorted; the package code, dates and the tool name/version are masked.
/// <para>
/// After an intended change, regenerate the snapshots and review the diff:
/// <c>$env:INSTALLO_UPDATE_SNAPSHOTS = "1"; dotnet test Installo.slnx --filter FullyQualifiedName~GoldenSnapshotTests</c>
/// </para>
/// </summary>
public sealed class GoldenSnapshotTests
{
    private const string UpdateVariable = "INSTALLO_UPDATE_SNAPSHOTS";

    private static readonly string[] TextExtensions = [".cmd", ".txt", ".ini", ".yaml", ".ps1"];

    [Theory]
    [InlineData("shell")]
    [InlineData("ini-eventlog")]
    public void SampleTablesMatchTheSnapshot(string sample)
    {
        using var samples = new SampleSet();

        // Git may check text files out with CRLF or LF; file sizes and hashes in the MSI must not depend on that.
        foreach (var file in Directory.EnumerateFiles(Path.Combine(samples.Directory_, sample), "*", SearchOption.AllDirectories)
            .Where(f => TextExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)))
        {
            File.WriteAllText(file, File.ReadAllText(file).ReplaceLineEndings("\n"));
        }

        var result = BuildPipeline.Run(new BuildPipelineOptions(samples.Yaml(sample + "/installo.yaml")) { Validate = false, Sign = false, WriteOutputs = false });
        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        var actual = Snapshot(result.MsiPath!);

        var stored = Path.Combine(Path.GetDirectoryName(SampleSet.SamplesDirectory)!, "tests", "Installo.Core.Tests", "Golden", "Snapshots", sample + ".txt");
        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(stored)!);
            File.WriteAllText(stored, actual);
            return;
        }

        Assert.True(File.Exists(stored), $"No snapshot '{stored}'. Set {UpdateVariable}=1 and run this test once.");
        var expected = File.ReadAllText(stored).ReplaceLineEndings("\n");
        var (e, a) = (expected.Split('\n'), actual.Split('\n'));
        var line = Enumerable.Range(0, Math.Min(e.Length, a.Length)).FirstOrDefault(i => e[i] != a[i], Math.Min(e.Length, a.Length));
        Assert.True(expected == actual,
            $"The MSI tables of samples/{sample} changed, first at line {line + 1}:\nstored: {e.ElementAtOrDefault(line)}\nbuilt:  {a.ElementAtOrDefault(line)}\n"
            + $"If the change is intended, set {UpdateVariable}=1, run the test and review the diff.");
    }

    private static List<string?[]> Query(MsiDatabase db, string sql, int columns)
    {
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

    private static string Snapshot(string msi)
    {
        var text = new StringBuilder();
        using var db = MsiDatabase.OpenReadOnly(msi);
        var summary = db.SummaryInfo;
        text.Append("== Summary ==\n");
        foreach (var (name, value) in new (string, object?)[]
        {
            ("Codepage", summary.Codepage), ("Title", summary.Title), ("Subject", summary.Subject), ("Author", summary.Author),
            ("Template", summary.Template), ("PageCount", summary.PageCount), ("WordCount", summary.WordCount), ("Security", summary.Security),
            ("RevisionNumber", "<package code>"), ("CreatingApplication", "<tool>"),
        })
        {
            text.Append(name).Append(": ").Append(Convert.ToString(value, CultureInfo.InvariantCulture)).Append('\n');
        }

        // ReadRows skips the system tables, so _Columns is queried directly.
        var columns = Query(db, "SELECT `Table`, `Number`, `Name`, `Type` FROM `_Columns`", 4)
            .GroupBy(r => r[0]!, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal);
        foreach (var table in columns)
        {
            var ordered = table.OrderBy(r => int.Parse(r[1]!, CultureInfo.InvariantCulture)).ToList();

            // Binary columns are streams; only their presence is part of the snapshot.
            var readable = ordered.Where(r => (int.Parse(r[3]!, CultureInfo.InvariantCulture) & 0x0FFF) != 0x0900).Select(r => r[2]!).ToArray();
            text.Append("\n== ").Append(table.Key).Append(" ==\n").AppendJoin('\t', readable).Append('\n');
            var rows = db.ReadRows(table.Key, readable)
                .Select(r => string.Join('\t', r.Select(v => (v ?? "").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t"))))
                .Order(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                text.Append(row).Append('\n');
            }
        }

        return text.ToString();
    }
}
