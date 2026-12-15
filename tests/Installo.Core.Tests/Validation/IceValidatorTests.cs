using System.Security.Cryptography;
using Installo.Core.Diagnostics;
using Installo.Core.Msi;
using Installo.Core.Validation;
using Xunit.Abstractions;

namespace Installo.Core.Tests.Validation;

public sealed class IceValidatorTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-ice-tests-" + Guid.NewGuid().ToString("N"));

    public IceValidatorTests(ITestOutputHelper output)
    {
        _output = output;
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() => Directory.Delete(_dir, true);

    /// <summary>Resolves the cube, or null when no Windows SDK / cube is available on this machine.</summary>
    private static string? TryLocateCub()
    {
        try
        {
            return IceCubLocator.Locate();
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    private string BuildBrokenMsi()
    {
        string path = Path.Combine(_dir, "broken.msi");
        using MsiDatabase db = MsiDatabase.Create(path);
        db.SetCodepage(1252);
        db.Execute("CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` LONGCHAR NOT NULL LOCALIZABLE PRIMARY KEY `Property`)");
        db.Execute("CREATE TABLE `Component` (`Component` CHAR(72) NOT NULL, `ComponentId` CHAR(38), `Directory_` CHAR(72) NOT NULL, `Attributes` SHORT NOT NULL, `Condition` CHAR(255), `KeyPath` CHAR(72) PRIMARY KEY `Component`)");
        db.Execute("INSERT INTO `Property` (`Property`, `Value`) VALUES (?, ?)", "ProductName", "Broken");
        db.Execute("INSERT INTO `Component` (`Component`, `ComponentId`, `Directory_`, `Attributes`) VALUES (?, ?, ?, ?)", "C1", "not-a-guid", "NoSuchDir", 0);
        SummaryInformation si = db.SummaryInfo;
        si.Codepage = 1252;
        si.Title = "Installation Database";
        si.Subject = "Broken";
        si.Author = "Installo";
        si.Template = "Intel;1033";
        si.RevisionNumber = "{" + Guid.NewGuid().ToString().ToUpperInvariant() + "}";
        si.PageCount = 200;
        si.WordCount = 2;
        si.CreatingApplication = "Installo";
        si.Security = 2;
        db.Commit();
        return path;
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    [Fact]
    public void ReportsIceErrorsAndLeavesOriginalUntouched()
    {
        string? cub = TryLocateCub();
        if (cub is null)
        {
            _output.WriteLine("SKIPPED: darice.cub not found (install Windows SDK MSI Tools or set INSTALLO_DARICE_CUB).");
            return;
        }

        string msi = BuildBrokenMsi();
        string before = Hash(msi);

        IReadOnlyList<Diagnostic> all = IceValidator.Validate(msi, cub, includeInfo: true);
        foreach (Diagnostic d in all)
        {
            _output.WriteLine(d.ToString());
        }

        Assert.Contains(all, d => d.Code == "ICE01"); // ICE01 only echoes time: proves the pipeline ran.
        Assert.Contains(all, d => d.Severity == Severity.Error && d.Code.StartsWith("ICE", StringComparison.Ordinal));
        Assert.Equal(before, Hash(msi));

        IReadOnlyList<Diagnostic> defaults = IceValidator.Validate(msi, cub);
        Assert.DoesNotContain(defaults, d => d.Severity == Severity.Info);
    }

    [Fact]
    public void SuppressDropsNamedIces()
    {
        string? cub = TryLocateCub();
        if (cub is null)
        {
            _output.WriteLine("SKIPPED: darice.cub not found.");
            return;
        }

        string msi = BuildBrokenMsi();
        IReadOnlyList<Diagnostic> baseline = IceValidator.Validate(msi, cub);
        string code = baseline.First(d => d.Severity == Severity.Error).Code;

        IReadOnlyList<Diagnostic> filtered = IceValidator.Validate(msi, cub, false, [code.ToLowerInvariant()]);
        Assert.DoesNotContain(filtered, d => d.Code == code);
    }

    [Fact]
    public void AutoLocatesCubWhenSdkIsPresent()
    {
        string? cub = TryLocateCub();
        if (cub is null)
        {
            _output.WriteLine("SKIPPED: Windows SDK MSI Tools not present on this machine.");
            return;
        }

        Assert.True(File.Exists(cub));
        Assert.EndsWith("darice.cub", cub, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MissingMsiThrows() =>
        Assert.Throws<FileNotFoundException>(() => IceValidator.Validate(Path.Combine(_dir, "nope.msi"), "x.cub"));

    [Theory]
    [InlineData("ICE03\t1\tBad value\thttp://x\tComponent\tComponentId\tC1", Severity.Error, "ICE03", "[Component.ComponentId: C1]")]
    [InlineData("ICE09\t2\tWarn", Severity.Warning, "ICE09", "Warn")]
    [InlineData("ICE01\t3\tTime", Severity.Info, "ICE01", "Time")]
    public void ParserMapsTypes(string line, Severity severity, string code, string fragment)
    {
        Diagnostic? d = IceMessageParser.ParseLine(line);
        Assert.NotNull(d);
        Assert.Equal(severity, d.Severity);
        Assert.Equal(code, d.Code);
        Assert.Contains(fragment, d.Message);
    }

    [Fact]
    public void CollapsePerUserIce91_replaces_per_file_warnings_with_one_info_line()
    {
        var input = new List<Diagnostic>
        {
            new("ICE91", Severity.Warning, "File 'a.dll' installs to a per-user folder"),
            new("ICE91", Severity.Warning, "File 'b.dll' installs to a per-user folder"),
            new("ICE03", Severity.Error, "Other problem"),
        };

        var result = IceValidator.CollapsePerUserIce91(input, perUser: true);

        Assert.Equal(2, result.Count);
        var info = Assert.Single(result, d => d.Code == "ICE91");
        Assert.Equal(Severity.Info, info.Severity);
        Assert.Contains("2 file(s)", info.Message);
        Assert.Contains(result, d => d.Code == "ICE03");
        Assert.Same(input, IceValidator.CollapsePerUserIce91(input, perUser: false));
    }
}
