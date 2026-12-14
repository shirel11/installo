using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Installo.Core.Outputs.Pdf;

/// <summary>
/// A minimal PDF writer for text documents: A4 pages, a title, headings, paragraphs, bullets, monospace code lines and simple tables.
/// It uses the standard Type1 fonts (Helvetica, Helvetica-Bold, Courier, WinAnsiEncoding), so nothing is embedded and
/// characters outside WinAnsi cannot be shown (see <see cref="PdfText.FirstUnsupported"/>). Output is deterministic: no dates,
/// the file id is a hash of the content.
/// </summary>
public sealed class PdfDocumentBuilder
{
    private const double PageWidth = 595;
    private const double PageHeight = 842;
    private const double Margin = 56;
    private const double Top = PageHeight - Margin;
    private const double Bottom = Margin + 12;
    private const double ContentWidth = PageWidth - 2 * Margin;
    private const double BodySize = 10;
    private const double BodyLeading = 13.5;
    private const double CodeSize = 8;
    private const double CodeLeading = 10.5;
    private const double TableSize = 9;
    private const double TableLeading = 12;
    private const double CellPad = 4;

    private readonly List<StringBuilder> _pages = [new StringBuilder()];
    private double _y = Top;

    /// <summary>Number of pages so far (a document always has at least one).</summary>
    public int PageCount => _pages.Count;

    /// <summary>Starts a new page.</summary>
    public PdfDocumentBuilder PageBreak()
    {
        if (_pages[^1].Length > 0)
            NewPage();
        return this;
    }

    /// <summary>Adds the document title (large bold text).</summary>
    public PdfDocumentBuilder Title(string text) => Block(text, PdfFont.HelveticaBold, 20, 25, 6, 14);

    /// <summary>Adds a heading: level 1 is large, 2 medium, 3 small.</summary>
    public PdfDocumentBuilder Heading(int level, string text) => level switch
    {
        <= 1 => Block(text, PdfFont.HelveticaBold, 20, 25, 6, 14),
        2 => Block(text, PdfFont.HelveticaBold, 14, 18, 8, 10),
        _ => Block(text, PdfFont.HelveticaBold, 11.5, 15, 6, 4),
    };

    /// <summary>Adds a wrapped paragraph.</summary>
    public PdfDocumentBuilder Paragraph(string text) => Lines(text, PdfFont.Helvetica, BodySize, BodyLeading, 0, 6);

    /// <summary>Adds a bullet list item.</summary>
    public PdfDocumentBuilder Bullet(string text)
    {
        Need(BodyLeading);
        Draw(PdfFont.Helvetica, BodySize, Margin + 4, _y - BodySize, "\u2022");
        return Lines(text, PdfFont.Helvetica, BodySize, BodyLeading, 16, 2);
    }

    /// <summary>Adds code lines in Courier on a light background; long lines are cut at the page width.</summary>
    public PdfDocumentBuilder Code(IEnumerable<string> lines)
    {
        var maxChars = (int)((ContentWidth - 2 * CellPad) / (0.6 * CodeSize));
        foreach (var line in lines)
        {
            var text = line.Replace("\t", "    ", StringComparison.Ordinal);
            var parts = text.Length == 0 ? [""] : Chunks(text, maxChars);
            foreach (var part in parts)
            {
                Need(CodeLeading);
                var page = _pages[^1];
                page.Append(Num(0.94)).Append(" g ").Append(Num(Margin)).Append(' ').Append(Num(_y - CodeLeading)).Append(' ')
                    .Append(Num(ContentWidth)).Append(' ').Append(Num(CodeLeading)).Append(" re f 0 g\n");
                Draw(PdfFont.Courier, CodeSize, Margin + CellPad, _y - CodeLeading + 2.5, part);
                _y -= CodeLeading;
            }
        }

        _y -= 6;
        return this;
    }

    /// <summary>Adds a table of text cells. The first row is the header.</summary>
    public PdfDocumentBuilder Table(IReadOnlyList<IReadOnlyList<string>> rows)
    {
        if (rows.Count == 0)
            return this;
        var columns = rows.Max(r => r.Count);
        var natural = new double[columns];
        for (var c = 0; c < columns; c++)
        {
            for (var r = 0; r < rows.Count; r++)
            {
                if (c < rows[r].Count)
                    natural[c] = Math.Max(natural[c], PdfText.Width(r == 0 ? PdfFont.HelveticaBold : PdfFont.Helvetica, TableSize, rows[r][c]) + 2 * CellPad);
            }
        }

        var widths = Fit(natural);
        for (var r = 0; r < rows.Count; r++)
        {
            var font = r == 0 ? PdfFont.HelveticaBold : PdfFont.Helvetica;
            var cells = new List<List<string>>();
            for (var c = 0; c < columns; c++)
                cells.Add(Wrap(c < rows[r].Count ? rows[r][c] : "", font, TableSize, widths[c] - 2 * CellPad));
            var height = cells.Max(l => l.Count) * TableLeading + 2 * CellPad - 2;
            Need(height + (r == 0 && rows.Count > 1 ? TableLeading + 2 * CellPad : 0));
            var page = _pages[^1];
            if (r == 0)
            {
                page.Append(Num(0.92)).Append(" g ").Append(Num(Margin)).Append(' ').Append(Num(_y - height)).Append(' ')
                    .Append(Num(ContentWidth)).Append(' ').Append(Num(height)).Append(" re f 0 g\n");
            }

            var x = Margin;
            for (var c = 0; c < columns; c++)
            {
                for (var i = 0; i < cells[c].Count; i++)
                    Draw(font, TableSize, x + CellPad, _y - CellPad - TableSize - i * TableLeading + 1, cells[c][i]);
                x += widths[c];
            }

            _y -= height;
            page.Append("0.8 G 0.5 w ").Append(Num(Margin)).Append(' ').Append(Num(_y)).Append(" m ")
                .Append(Num(Margin + ContentWidth)).Append(' ').Append(Num(_y)).Append(" l S\n");
        }

        _y -= 8;
        return this;
    }

    /// <summary>Writes the PDF. <paramref name="footer"/> (optional) is printed at the bottom of each page followed by the page number.</summary>
    public byte[] Build(string? title = null, string? footer = null)
    {
        for (var i = 0; i < _pages.Count; i++)
        {
            if (footer is null)
                continue;
            var label = $"{footer}  -  page {i + 1} of {_pages.Count}";
            var x = PageWidth - Margin - PdfText.Width(PdfFont.Helvetica, 8, label);
            _pages[i].Append("0.4 g ");
            Draw(_pages[i], PdfFont.Helvetica, 8, x, Margin - 14, label);
        }

        var ms = new MemoryStream();
        var offsets = new List<long>();

        void Raw(string s) => ms.Write(Encoding.Latin1.GetBytes(s));
        void Object(int number, string body)
        {
            while (offsets.Count < number)
                offsets.Add(0);
            offsets[number - 1] = ms.Position;
            Raw($"{number} 0 obj\n{body}\nendobj\n");
        }

        Raw("%PDF-1.4\n");
        ms.Write([(byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n']);

        // 1 catalog, 2 pages, 3..5 fonts, 6 info, then a page and a content stream per page.
        var firstPage = 7;
        var kids = string.Join(" ", Enumerable.Range(0, _pages.Count).Select(i => $"{firstPage + 2 * i} 0 R"));
        Object(1, "<< /Type /Catalog /Pages 2 0 R >>");
        Object(2, $"<< /Type /Pages /Kids [{kids}] /Count {_pages.Count} >>");
        foreach (var font in Enum.GetValues<PdfFont>())
            Object(3 + (int)font, $"<< /Type /Font /Subtype /Type1 /BaseFont /{PdfText.BaseName(font)} /Encoding /WinAnsiEncoding >>");
        Object(6, "<< /Producer (Installo)" + (title is null ? "" : " /Title " + PdfText.Literal(title)) + " >>");
        for (var i = 0; i < _pages.Count; i++)
        {
            var content = _pages[i].ToString();
            var page = firstPage + 2 * i;
            Object(page, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Num(PageWidth)} {Num(PageHeight)}] " +
                         $"/Resources << /Font << /F1 3 0 R /F2 4 0 R /F3 5 0 R >> >> /Contents {page + 1} 0 R >>");
            Object(page + 1, $"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        }

        var xref = ms.Position;
        var size = offsets.Count + 1;
        var id = Convert.ToHexString(SHA256.HashData(ms.ToArray()).AsSpan(0, 16));
        Raw($"xref\n0 {size}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
            Raw(offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        Raw($"trailer\n<< /Size {size} /Root 1 0 R /Info 6 0 R /ID [<{id}> <{id}>] >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private PdfDocumentBuilder Block(string text, PdfFont font, double size, double leading, double after, double before)
    {
        // Keep a heading together with at least two lines of what follows.
        if (_pages[^1].Length > 0)
        {
            _y -= before;
            Need(leading + 2 * BodyLeading);
        }

        return Lines(text, font, size, leading, 0, after);
    }

    private PdfDocumentBuilder Lines(string text, PdfFont font, double size, double leading, double indent, double after)
    {
        foreach (var line in Wrap(text, font, size, ContentWidth - indent))
        {
            Need(leading);
            Draw(font, size, Margin + indent, _y - size, line);
            _y -= leading;
        }

        _y -= after;
        return this;
    }

    private void Need(double height)
    {
        if (_y - height < Bottom)
            NewPage();
    }

    private void NewPage()
    {
        _pages.Add(new StringBuilder());
        _y = Top;
    }

    private void Draw(PdfFont font, double size, double x, double y, string text) => Draw(_pages[^1], font, size, x, y, text);

    private static void Draw(StringBuilder page, PdfFont font, double size, double x, double y, string text)
    {
        if (text.Length == 0)
            return;
        page.Append("BT /F").Append((int)font + 1).Append(' ').Append(Num(size)).Append(" Tf 1 0 0 1 ")
            .Append(Num(x)).Append(' ').Append(Num(y)).Append(" Tm ").Append(PdfText.Literal(text)).Append(" Tj ET\n");
        page.Append("0 g\n");
    }

    private static double[] Fit(double[] natural)
    {
        var widths = new double[natural.Length];
        var remaining = ContentWidth;
        var left = natural.Length;
        foreach (var i in Enumerable.Range(0, natural.Length).OrderBy(i => natural[i]))
        {
            var share = remaining / left;
            widths[i] = Math.Min(natural[i], share);
            remaining -= widths[i];
            left--;
        }

        return widths;
    }

    private static List<string> Wrap(string text, PdfFont font, double size, double width)
    {
        var lines = new List<string>();
        var current = "";
        foreach (var word in text.Replace("\t", "    ", StringComparison.Ordinal).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = current.Length == 0 ? word : current + " " + word;
            if (PdfText.Width(font, size, candidate) <= width)
            {
                current = candidate;
                continue;
            }

            if (current.Length > 0)
            {
                lines.Add(current);
                current = "";
            }

            var rest = word;
            while (PdfText.Width(font, size, rest) > width && rest.Length > 1)
            {
                var cut = 1;
                while (cut < rest.Length && PdfText.Width(font, size, rest[..(cut + 1)]) <= width)
                    cut++;
                lines.Add(rest[..cut]);
                rest = rest[cut..];
            }

            current = rest;
        }

        if (current.Length > 0 || lines.Count == 0)
            lines.Add(current);
        return lines;
    }

    private static IEnumerable<string> Chunks(string text, int size)
    {
        for (var i = 0; i < text.Length; i += size)
            yield return text.Substring(i, Math.Min(size, text.Length - i));
    }

    private static string Num(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
