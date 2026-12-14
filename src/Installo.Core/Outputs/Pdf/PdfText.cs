using System.Text;

namespace Installo.Core.Outputs.Pdf;

/// <summary>The three standard PDF fonts the writer uses (no embedding needed).</summary>
public enum PdfFont
{
    /// <summary>Helvetica.</summary>
    Helvetica,

    /// <summary>Helvetica-Bold.</summary>
    HelveticaBold,

    /// <summary>Courier (fixed width).</summary>
    Courier,
}

/// <summary>Text encoding (WinAnsi) and glyph widths of the standard fonts.</summary>
public static class PdfText
{
    // Windows-1252 characters in 0x80-0x9F: Unicode code point and byte.
    private static readonly (int Unicode, byte Byte)[] Specials =
    [
        (0x20AC, 0x80), (0x201A, 0x82), (0x0192, 0x83), (0x201E, 0x84), (0x2026, 0x85), (0x2020, 0x86), (0x2021, 0x87),
        (0x02C6, 0x88), (0x2030, 0x89), (0x0160, 0x8A), (0x2039, 0x8B), (0x0152, 0x8C), (0x017D, 0x8E), (0x2018, 0x91),
        (0x2019, 0x92), (0x201C, 0x93), (0x201D, 0x94), (0x2022, 0x95), (0x2013, 0x96), (0x2014, 0x97), (0x02DC, 0x98),
        (0x2122, 0x99), (0x0161, 0x9A), (0x203A, 0x9B), (0x0153, 0x9C), (0x017E, 0x9E), (0x0178, 0x9F),
    ];

    // Advance widths (1000 units per em) of ASCII 32..126, from the Adobe core font metrics.
    private static readonly short[] Helvetica =
    [
        278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278,
        556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 278, 278, 584, 584, 584, 556,
        1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778,
        667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556,
        333, 556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556,
        556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584,
    ];

    private static readonly short[] HelveticaBold =
    [
        278, 333, 474, 556, 556, 889, 722, 238, 333, 333, 389, 584, 278, 333, 278, 278,
        556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 333, 333, 584, 584, 584, 611,
        975, 722, 722, 722, 722, 667, 611, 778, 722, 278, 556, 722, 611, 833, 722, 778,
        667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 333, 278, 333, 584, 556,
        333, 556, 611, 556, 611, 556, 333, 611, 611, 278, 278, 556, 278, 889, 611, 611,
        611, 611, 389, 556, 333, 611, 556, 778, 556, 556, 500, 389, 280, 389, 584,
    ];

    /// <summary>The PDF base font name.</summary>
    public static string BaseName(PdfFont font) => font switch
    {
        PdfFont.HelveticaBold => "Helvetica-Bold",
        PdfFont.Courier => "Courier",
        _ => "Helvetica",
    };

    /// <summary>Maps a character to its WinAnsi byte; false when the standard fonts cannot show it.</summary>
    public static bool TryMap(char c, out byte value)
    {
        if (c is >= ' ' and <= '~' or >= '\u00A0' and <= '\u00FF')
        {
            value = (byte)c;
            return true;
        }

        foreach (var (unicode, b) in Specials)
        {
            if (unicode == c)
            {
                value = b;
                return true;
            }
        }

        value = 0;
        return false;
    }

    /// <summary>The first character (other than tab and line breaks) that WinAnsi cannot show, or null when all can be shown.</summary>
    public static char? FirstUnsupported(string text)
    {
        foreach (var c in text)
        {
            if (c is '\t' or '\r' or '\n')
                continue;
            if (!TryMap(c, out _))
                return c;
        }

        return null;
    }

    /// <summary>Width in points of <paramref name="text"/> at <paramref name="size"/> points.</summary>
    public static double Width(PdfFont font, double size, string text)
    {
        if (font == PdfFont.Courier)
            return text.Length * 0.6 * size;
        var table = font == PdfFont.HelveticaBold ? HelveticaBold : Helvetica;
        double total = 0;
        foreach (var c in text)
            total += c is >= ' ' and <= '~' ? table[c - ' '] : 556;
        return total / 1000 * size;
    }

    /// <summary>The text as a PDF literal string in parentheses (ASCII only; other bytes as octal escapes). Unsupported characters become '?'.</summary>
    public static string Literal(string text)
    {
        var sb = new StringBuilder("(");
        foreach (var c in text)
        {
            if (!TryMap(c, out var b))
                b = (byte)'?';
            if (b is (byte)'(' or (byte)')' or (byte)'\\')
                sb.Append('\\').Append((char)b);
            else if (b is >= 0x20 and < 0x7F)
                sb.Append((char)b);
            else
                sb.Append('\\').Append(Convert.ToString(b, 8).PadLeft(3, '0'));
        }

        return sb.Append(')').ToString();
    }
}
