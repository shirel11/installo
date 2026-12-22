using System.Reflection;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Lint;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Tests.Build;

namespace Installo.Core.Tests.Lint;

/// <summary>Rules and edges of the upgrade guard that UpgradeGuardTests and MinorUpgradeTests do not cover.</summary>
public sealed class UpgradeLintRuleTests : BuildTestBase
{
    private static readonly Guid FixedCode = Guid.Parse("1B2C3D4E-5F60-4718-8293-A4B5C6D7E8F9");

    private string Release(MsiVersion version, string name, Guid? productCode = null) =>
        BuildOk(NewProject(p => p with { Product = p.Product with { Version = version, ProductCode = productCode } }), name).OutputPath!;

    [Fact]
    public void CodesAreUniqueAndInTheLintRange()
    {
        var codes = typeof(UpgradeCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (string)f.GetRawConstantValue()!).ToList();

        Assert.Equal(codes.Count, codes.Distinct().Count());
        Assert.All(codes, c => Assert.Matches("^INS4[0-9]{3}$", c));
    }

    [Fact]
    public void ComparingAReleaseWithItselfOnlyReportsTheVersion()
    {
        var msi = Release(new MsiVersion(1, 0, 0), "same.msi");

        var found = UpgradeGuard.Compare(msi, msi);

        Assert.Contains(found, d => d.Code == UpgradeCodes.VersionNotIncreased);
        Assert.DoesNotContain(found, d => d.Code == UpgradeCodes.PackageCodeUnchanged);
    }

    [Fact]
    public void MinorUpgradeWithAnotherProductCodeInTheBaselineIsAWarning()
    {
        var previous = Release(new MsiVersion(1, 0, 0), "a.msi");
        var current = Release(new MsiVersion(1, 0, 1), "b.msi", FixedCode);

        var found = UpgradeGuard.Compare(previous, current, minorUpgrade: true);

        var d = Assert.Single(found, x => x.Code == UpgradeCodes.ProductCodeUnchanged);
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Contains("minor upgrade", d.Message);
    }

    [Fact]
    public void MinorUpgradeDoesNotRunTheMajorUpgradeSequenceChecks()
    {
        var previous = Release(new MsiVersion(1, 0, 0), "a.msi", FixedCode);
        var current = Release(new MsiVersion(1, 0, 1), "b.msi", FixedCode);

        var found = UpgradeGuard.Compare(previous, current, minorUpgrade: true);

        Assert.DoesNotContain(found, d => d.Code is UpgradeCodes.RemoveExistingMissing or UpgradeCodes.RemoveExistingTooLate);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFileThatIsNotAnMsiIsReportedOnEitherSide(bool previousIsBad)
    {
        var good = Release(new MsiVersion(1, 0, 0), "good.msi");
        var bad = Path.Combine(Root, "bad.msi");
        File.WriteAllText(bad, "not an msi");

        var found = previousIsBad ? UpgradeGuard.Compare(bad, good) : UpgradeGuard.Compare(good, bad);

        Assert.Equal(UpgradeCodes.Unreadable, Assert.Single(found).Code);
    }

    [Fact]
    public void ReportOfAnUnreadableMsiStillListsTheFindings()
    {
        var finding = new Diagnostic(UpgradeCodes.Unreadable, Severity.Error, "first | line\r\nsecond");

        var text = UpgradeReport.ToMarkdown(Path.Combine(Root, "no-a.msi"), Path.Combine(Root, "no-b.msi"), [finding]);

        Assert.Contains("could not be read", text);
        Assert.Contains(@"| INS4099 | Error | first \| line  second |", text);
    }

    [Fact]
    public void AnEmptyDatabaseIsComparedWithoutThrowing()
    {
        var empty = Path.Combine(Root, "empty.msi");
        using (var db = MsiDatabase.Create(empty))
        {
            db.Commit();
        }

        var found = UpgradeGuard.Compare(empty, empty);

        Assert.Contains(found, d => d.Code == UpgradeCodes.VersionNotIncreased);
    }
}
