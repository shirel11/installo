using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Installo.Core.Model;
using Installo.Core.Outputs;
using Installo.Core.Outputs.Pdf;
using Installo.Core.Tests.Build;

namespace Installo.Core.Tests.Outputs;

/// <summary>The minimal PDF writer and the PDF deployment guide.</summary>
public sealed class PdfTests : BuildTestBase
{
    private const string Guide = """
        # Acme Notes 1.0.0 - IT deployment guide

        ## Product summary

        | Item | Value |
        | --- | --- |
        | Product | Acme Notes |
        | SHA-256 | `0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef` |

        ## Commands

        ```bat
        rem Silent install
        msiexec /i "Acme.msi" /qn /norestart
        ```

        Add `/l*v <file>` for a **verbose** log (a \| b).

        ### Services

        - first item (with parentheses)
        - second item
        """;

    private static string Text(byte[] pdf) => Encoding.Latin1.GetString(pdf);

    private static List<string> Contents(string pdf) =>
        [.. Regex.Matches(pdf, @"stream\n(.*?)\nendstream", RegexOptions.Singleline).Select(m => m.Groups[1].Value)];

    private static int Pages(string pdf) => Regex.Matches(pdf, @"/Type /Page /").Count;

    private static void AssertValidStructure(byte[] bytes)
    {
        var pdf = Text(bytes);
        Assert.StartsWith("%PDF-1.", pdf, StringComparison.Ordinal);
        Assert.EndsWith("%%EOF\n", pdf, StringComparison.Ordinal);

        var startxref = Regex.Match(pdf, @"startxref\n(\d+)\n%%EOF");
        Assert.True(startxref.Success);
        var xrefOffset = int.Parse(startxref.Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.StartsWith("xref\n0 ", pdf[xrefOffset..], StringComparison.Ordinal);

        var header = Regex.Match(pdf[xrefOffset..], @"^xref\n0 (\d+)\n");
        var count = int.Parse(header.Groups[1].Value, CultureInfo.InvariantCulture);
        var entries = pdf[(xrefOffset + header.Length)..];
        Assert.StartsWith("0000000000 65535 f \n", entries, StringComparison.Ordinal);
        for (var n = 1; n < count; n++)
        {
            var entry = entries.Substring(n * 20, 20);
            Assert.Matches(@"^\d{10} 00000 n \n$", entry);
            var offset = int.Parse(entry[..10], CultureInfo.InvariantCulture);
            Assert.StartsWith($"{n} 0 obj\n", pdf[offset..], StringComparison.Ordinal);
        }

        var trailer = Regex.Match(pdf, @"trailer\n<< /Size (\d+) /Root 1 0 R");
        Assert.True(trailer.Success);
        Assert.Equal(count, int.Parse(trailer.Groups[1].Value, CultureInfo.InvariantCulture));

        // Stream lengths are exact.
        foreach (Match m in Regex.Matches(pdf, @"/Length (\d+) >>\nstream\n(.*?)\nendstream", RegexOptions.Singleline))
            Assert.Equal(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), m.Groups[2].Length);
    }

    [Fact]
    public void Builder_writes_a_valid_document_with_the_standard_fonts()
    {
        var bytes = new PdfDocumentBuilder().Title("Hello").Paragraph("World").Build("Hello", "Hello");
        AssertValidStructure(bytes);
        var pdf = Text(bytes);
        Assert.Equal(1, Pages(pdf));
        Assert.Contains("/BaseFont /Helvetica /Encoding /WinAnsiEncoding", pdf, StringComparison.Ordinal);
        Assert.Contains("/BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding", pdf, StringComparison.Ordinal);
        Assert.Contains("/BaseFont /Courier /Encoding /WinAnsiEncoding", pdf, StringComparison.Ordinal);
        Assert.Contains("(Hello) Tj", pdf, StringComparison.Ordinal);
        Assert.Contains("(World) Tj", pdf, StringComparison.Ordinal);
        Assert.Contains("page 1 of 1", pdf, StringComparison.Ordinal);
    }

    [Fact]
    public void Long_text_flows_to_more_pages_and_page_breaks_start_a_new_page()
    {
        var pdf = new PdfDocumentBuilder();
        pdf.Title("Long");
        for (var i = 0; i < 120; i++)
            pdf.Paragraph($"Paragraph {i} " + string.Join(' ', Enumerable.Repeat("word", 30)));
        var bytes = pdf.Build("t", "t");
        AssertValidStructure(bytes);
        var text = Text(bytes);
        var pages = Pages(text);
        Assert.True(pages > 2);
        Assert.Contains("/Count " + pages, text, StringComparison.Ordinal);
        Assert.Contains($"page {pages} of {pages}", text, StringComparison.Ordinal);

        var one = new PdfDocumentBuilder().Paragraph("a").PageBreak().Paragraph("b");
        Assert.Equal(2, one.PageCount);
        Assert.Equal(1, new PdfDocumentBuilder().PageBreak().PageCount);
    }

    [Fact]
    public void Renderer_puts_headings_code_tables_and_bullets_into_the_content_streams()
    {
        var bytes = MarkdownPdfRenderer.Render(Guide, "Acme Notes");
        AssertValidStructure(bytes);
        var content = string.Join("\n", Contents(Text(bytes)));
        Assert.Contains("(Acme Notes 1.0.0 - IT deployment guide) Tj", content, StringComparison.Ordinal);
        Assert.Contains("(Product summary) Tj", content, StringComparison.Ordinal);
        Assert.Contains("(Commands) Tj", content, StringComparison.Ordinal);
        Assert.Contains("(Services) Tj", content, StringComparison.Ordinal);
        Assert.Contains("/F3 8 Tf", content, StringComparison.Ordinal);
        Assert.Contains("(msiexec /i \"Acme.msi\" /qn /norestart) Tj", content, StringComparison.Ordinal);
        Assert.Contains("(Acme Notes) Tj", content, StringComparison.Ordinal);
        Assert.Contains("(first item \\(with parentheses\\)) Tj", content, StringComparison.Ordinal);
        Assert.DoesNotContain("**", content, StringComparison.Ordinal);
        Assert.DoesNotContain("---", content.Replace("0 g", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("a | b", content, StringComparison.Ordinal);
    }

    [Fact]
    public void Long_unbreakable_values_are_wrapped_inside_the_page()
    {
        var bytes = MarkdownPdfRenderer.Render("| A | B |\n| --- | --- |\n| 1 | " + new string('x', 400) + " |\n", "t");
        AssertValidStructure(bytes);
        foreach (Match m in Regex.Matches(Text(bytes), @"1 0 0 1 ([\d.]+) [\d.]+ Tm \((x+)\) Tj"))
            Assert.True(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) + PdfText.Width(PdfFont.Helvetica, 9, m.Groups[2].Value) <= 595 - 56 + 0.5);
    }

    [Fact]
    public void Output_is_deterministic_and_has_no_dates()
    {
        var a = MarkdownPdfRenderer.Render(Guide, "Acme Notes");
        var b = MarkdownPdfRenderer.Render(Guide, "Acme Notes");
        Assert.Equal(a, b);
        var text = Text(a);
        Assert.DoesNotContain("/CreationDate", text, StringComparison.Ordinal);
        Assert.DoesNotContain("/ModDate", text, StringComparison.Ordinal);
        Assert.NotEqual(a, MarkdownPdfRenderer.Render(Guide + "\nMore.\n", "Acme Notes"));
    }

    [Fact]
    public void Text_encoding_escapes_and_maps_winansi()
    {
        Assert.Equal(@"(a \(b\) c\\d)", PdfText.Literal(@"a (b) c\d"));
        Assert.Equal(@"(caf\351 \223x\224 \225)", PdfText.Literal("caf\u00E9 \u201Cx\u201D \u2022"));
        Assert.Equal("(?)", PdfText.Literal("\u05D0"));
        Assert.Null(PdfText.FirstUnsupported("Latin text, caf\u00E9, \u20AC\r\n\t"));
        Assert.Equal('\u05D0', PdfText.FirstUnsupported("abc \u05D0"));
        Assert.True(PdfText.Width(PdfFont.HelveticaBold, 10, "Hello") > PdfText.Width(PdfFont.Helvetica, 10, "Hello"));
        Assert.Equal(60, PdfText.Width(PdfFont.Courier, 10, "ten chars!"), 6);
    }

    private (InstalloProject Project, MsiInfo Info) Built(Func<InstalloProject, InstalloProject>? change = null)
    {
        var project = NewProject(change);
        return (project, MsiInfo.Read(BuildOk(project).OutputPath!));
    }

    [Fact]
    public void Guide_pdf_has_the_content_of_the_markdown_guide()
    {
        var (project, info) = Built();
        var path = Path.Combine(Root, "guide", "out-deployment-guide.pdf");
        var result = DeploymentGuidePdfWriter.Write(project, info, path);
        Assert.Empty(result.Diagnostics);
        Assert.Equal(path, Assert.Single(result.Files));

        var bytes = File.ReadAllBytes(path);
        AssertValidStructure(bytes);
        var content = string.Join("\n", Contents(Text(bytes)));
        Assert.Contains("(Test App 1.2.3 - IT deployment guide) Tj", content, StringComparison.Ordinal);
        foreach (var heading in new[] { "Product summary", "Commands", "Public properties", "Exit codes", "Intune", "What is installed", "Upgrade behavior", "System requirements" })
            Assert.Contains($"({heading}) Tj", content, StringComparison.Ordinal);
        Assert.Contains(info.ProductCode.Trim('{', '}').Split('-')[0], content, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(bytes, MarkdownPdfRenderer.Render(DeploymentGuideWriter.Render(project, info), "Test App 1.2.3 - IT deployment guide"));
    }

    [Fact]
    public void Hebrew_text_skips_the_pdf_with_an_info_and_keeps_the_markdown()
    {
        var (project, info) = Built(p => p with { Product = p.Product with { Description = "\u05EA\u05D9\u05D0\u05D5\u05E8" } });
        var folder = Path.Combine(Root, "he");
        var result = OutputsWriterWrite(project, info, folder);
        Assert.DoesNotContain(result.Files, f => f.EndsWith(".pdf", StringComparison.Ordinal));
        Assert.Contains(result.Files, f => f.EndsWith("-deployment-guide.md", StringComparison.Ordinal));
        var d = Assert.Single(result.Diagnostics, d => d.Code == ExtraOutputCodes.GuidePdfUnsupportedText);
        Assert.Equal(Installo.Core.Diagnostics.Severity.Info, d.Severity);
        Assert.Contains("U+05EA", d.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(folder, "*.pdf"));
    }

    [Fact]
    public void OutputsWriter_writes_the_pdf_next_to_the_markdown_guide()
    {
        var (project, info) = Built();
        var result = OutputsWriterWrite(project, info, Path.Combine(Root, "both"));
        Assert.Contains(result.Files, f => f.EndsWith("-deployment-guide.md", StringComparison.Ordinal));
        var pdf = Assert.Single(result.Files, f => f.EndsWith("-deployment-guide.pdf", StringComparison.Ordinal));
        AssertValidStructure(File.ReadAllBytes(pdf));
    }

    private static OutputsResult OutputsWriterWrite(InstalloProject project, MsiInfo info, string folder) =>
        Installo.Core.Pipeline.OutputsWriter.Write(project, info.Path, folder, new OutputsSpec(Intune: false, Winget: false, Guide: true) { GuidePdf = true });
}
