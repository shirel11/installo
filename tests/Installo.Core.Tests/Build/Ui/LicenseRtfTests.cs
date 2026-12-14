using Installo.Core.Build.Ui;

namespace Installo.Core.Tests.Build.Ui;

public sealed class LicenseRtfTests
{
    [Fact]
    public void Markdown_HeadingsAreBoldAndLarger()
    {
        var rtf = LicenseRtf.FromMarkdown("# Title\n\n## Sub\n\n### Small");
        Assert.StartsWith(@"{\rtf1\ansi", rtf);
        Assert.Contains(@"\b\fs36 Title\b0\fs20\par", rtf);
        Assert.Contains(@"\b\fs30 Sub\b0", rtf);
        Assert.Contains(@"\b\fs26 Small\b0", rtf);
        Assert.EndsWith("}", rtf);
    }

    [Fact]
    public void Markdown_ParagraphsJoinLinesAndSplitOnBlankLines()
    {
        var rtf = LicenseRtf.FromMarkdown("first line\nsecond line\n\nnext paragraph");
        Assert.Contains(@"\pard\sa160 first line second line\par", rtf);
        Assert.Contains(@"\pard\sa160 next paragraph\par", rtf);
    }

    [Fact]
    public void Markdown_BulletsBecomeIndentedItemsWithABullet()
    {
        var rtf = LicenseRtf.FromMarkdown("- one\n* two **bold** text\n+ three");
        Assert.Contains(@"\u8226?\tab one\par", rtf);
        Assert.Contains(@"\u8226?\tab two \b bold\b0  text\par", rtf);
        Assert.Contains(@"\tab three\par", rtf);
    }

    [Fact]
    public void Escape_HandlesSpecialAndNonAsciiCharacters()
    {
        Assert.Equal(@"a\\b \{x\} caf\u233? \u1513?\u1500?\u1493?\u1501?", LicenseRtf.Escape("a\\b {x} café שלום"));
        Assert.Equal(@"\u-10179?\u-8704?", LicenseRtf.Escape("\U0001F600"));
        Assert.Equal(@"a\tab b", LicenseRtf.Escape("a\tb"));
    }

    [Fact]
    public void Markdown_EscapesInsideHeadingsAndLinks()
    {
        var rtf = LicenseRtf.FromMarkdown("# C:\\dir {x}\n\nSee [docs](http://x.test/a_b) now");
        Assert.Contains(@"C:\\dir \{x\}", rtf);
        Assert.Contains("See docs (http://x.test/a_b) now", rtf);
    }

    [Fact]
    public void PlainText_KeepsLines()
    {
        var rtf = LicenseRtf.FromPlainText("line 1\r\n\r\nline {3}\n");
        Assert.Contains(@"\pard line 1\par", rtf);
        Assert.Contains("\\pard \\par\n", rtf);
        Assert.Contains(@"\pard line \{3\}\par", rtf);
    }

    [Fact]
    public void Output_IsPureAscii()
    {
        var rtf = LicenseRtf.FromMarkdown("# שלום\n\ntext é – “quoted”");
        Assert.All(rtf, c => Assert.True(c < 128));
    }
}
