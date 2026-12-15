using Installo.Core.Authoring;
using Installo.Core.Detect;

namespace Installo.Core.Tests.Detect;

public sealed class DiagnosticCatalogTests
{
    [Fact]
    public void Known_codes_have_severity_meaning_and_area_and_lookup_ignores_case()
    {
        var entry = DiagnosticCatalog.Find("ins1002");

        Assert.NotNull(entry);
        Assert.Equal("INS1002", entry.Code);
        Assert.Equal("error", entry.Severity);
        Assert.Contains("not part of the format", entry.Meaning);
        Assert.StartsWith("parsing", entry.Area, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("ins1002", entry.Anchor);
    }

    [Fact]
    public void Unknown_codes_are_null_and_every_documented_code_is_listed()
    {
        Assert.Null(DiagnosticCatalog.Find("INS0000"));
        Assert.True(DiagnosticCatalog.All.Count() > 100);
        Assert.All(DiagnosticCatalog.All, e => Assert.False(string.IsNullOrWhiteSpace(e.Meaning)));
    }

    [Fact]
    public void Parse_reads_rows_under_their_heading()
    {
        var map = DiagnosticCatalog.Parse("## INS9xxx: import\n\n| Code | Severity | Meaning |\n|---|---|---|\n| <a id=\"ins9001\"></a>`INS9001` | Warning | Something. |\n");

        var entry = map["INS9001"];
        Assert.Equal("warning", entry.Severity);
        Assert.Equal("Something.", entry.Meaning);
        Assert.Equal("import", entry.Area);
    }
}

public sealed class EnvironmentDoctorTests
{
    [Fact]
    public void Run_reports_every_check_with_a_fix_for_each_warning()
    {
        var report = EnvironmentDoctor.Run();

        var ids = report.Checks.Select(c => c.Id).ToList();
        foreach (var id in new[] { "os", "runtime", "msi", "signtool", "ice", "patchwiz", "makeappx", "embeddedUi", "bootstrapper", "updater", "sandbox" })
        {
            Assert.Contains(id, ids);
        }

        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(report.Checks, c => Assert.Contains(c.Status, new[] { "ok", "warning", "info" }));
        Assert.All(report.Checks.Where(c => c.Status == "warning"), c =>
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Fix));
            Assert.False(string.IsNullOrWhiteSpace(c.Needed));
        });
        Assert.Equal(report.Checks.All(c => c.Status != "warning"), report.Healthy);
        Assert.Equal("ok", report.Checks.First(c => c.Id == "msi").Status);
    }
}
