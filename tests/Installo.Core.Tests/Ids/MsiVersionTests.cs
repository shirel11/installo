using Installo.Core.Ids;

namespace Installo.Core.Tests.Ids;

public class MsiVersionTests
{
    [Fact]
    public void Parses_three_and_four_fields()
    {
        Assert.Equal(new MsiVersion(1, 2, 3), MsiVersion.Parse("1.2.3"));
        Assert.Equal(new MsiVersion(1, 2, 3, 4), MsiVersion.Parse("1.2.3.4"));
        Assert.Equal("1.2.3.4", MsiVersion.Parse("1.2.3.4").ToString());
    }

    [Theory]
    [InlineData("255.255.65535.65535")]
    [InlineData("0.0.0")]
    public void Accepts_limits(string text) => Assert.True(MsiVersion.TryParse(text, out _, out _));

    [Theory]
    [InlineData("256.0.0", "major")]
    [InlineData("1.256.0", "minor")]
    [InlineData("1.0.65536", "build")]
    [InlineData("1.0.0.65536", "revision")]
    [InlineData("1.2", "3 or 4")]
    [InlineData("1.2.3.4.5", "3 or 4")]
    [InlineData("1.x.3", "minor")]
    [InlineData("1.-2.3", "minor")]
    [InlineData("", "empty")]
    public void Rejects_invalid(string text, string expectedWord)
    {
        Assert.False(MsiVersion.TryParse(text, out _, out var error));
        Assert.Contains(expectedWord, error);
    }

    [Fact]
    public void Parse_throws_format_exception() => Assert.Throws<FormatException>(() => MsiVersion.Parse("1.2"));

    [Fact]
    public void Upgrade_comparison_ignores_revision()
    {
        var a = MsiVersion.Parse("1.2.3.1");
        var b = MsiVersion.Parse("1.2.3.9");
        Assert.Equal(0, a.CompareForUpgrade(b));
        Assert.True(a.CompareTo(b) < 0);
        Assert.True(MsiVersion.Parse("1.3.0").CompareForUpgrade(MsiVersion.Parse("1.2.9")) > 0);
        Assert.True(MsiVersion.Parse("2.0.0").CompareForUpgrade(MsiVersion.Parse("1.99.99")) > 0);
        Assert.True(MsiVersion.Parse("1.2.3").CompareForUpgrade(MsiVersion.Parse("1.2.4")) < 0);
    }

    [Fact]
    public void Warns_only_for_nonzero_revision()
    {
        Assert.Null(MsiVersion.Parse("1.2.3").RevisionWarning);
        Assert.Null(MsiVersion.Parse("1.2.3.0").RevisionWarning);
        Assert.Contains("ignored", MsiVersion.Parse("1.2.3.4").RevisionWarning);
    }
}
