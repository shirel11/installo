using System.Text.RegularExpressions;

namespace Installo.Core.Outputs.Pdf;

/// <summary>
/// Renders the small Markdown subset of the deployment guide (headings, paragraphs, bullets, fenced code, tables, bold and code spans)
/// as a PDF with <see cref="PdfDocumentBuilder"/>.
/// </summary>
public static partial class MarkdownPdfRenderer
{
    [GeneratedRegex(@"(?<!\\)\|")]
    private static partial Regex CellSeparator();

    /// <summary>Renders <paramref name="markdown"/>; the first level 1 heading is the title.</summary>
    /// <param name="markdown">The guide text.</param>
    /// <param name="title">Document title for the PDF properties and the page footer.</param>
    public static byte[] Render(string markdown, string title)
    {
        var pdf = new PdfDocumentBuilder();
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var paragraph = new List<string>();

        void Flush()
        {
            if (paragraph.Count > 0)
                pdf.Paragraph(Inline(string.Join(' ', paragraph)));
            paragraph.Clear();
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                Flush();
                var code = new List<string>();
                for (i++; i < lines.Length && !lines[i].StartsWith("```", StringComparison.Ordinal); i++)
                    code.Add(lines[i]);
                pdf.Code(code);
            }
            else if (line.StartsWith('|'))
            {
                Flush();
                var rows = new List<IReadOnlyList<string>>();
                for (; i < lines.Length && lines[i].StartsWith('|'); i++)
                {
                    var cells = Cells(lines[i]);
                    if (!cells.All(c => c.Length > 0 && c.All(ch => ch == '-')))
                        rows.Add(cells);
                }

                i--;
                pdf.Table(rows);
            }
            else if (line.StartsWith('#'))
            {
                Flush();
                var level = line.TakeWhile(c => c == '#').Count();
                var text = Inline(line[level..].Trim());
                if (level == 1)
                    pdf.Title(text);
                else
                    pdf.Heading(level, text);
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                Flush();
                pdf.Bullet(Inline(line[2..]));
            }
            else if (string.IsNullOrWhiteSpace(line))
                Flush();
            else
                paragraph.Add(line.Trim());
        }

        Flush();
        return pdf.Build(title, title);
    }

    private static List<string> Cells(string line)
    {
        var inner = line.Trim();
        inner = inner.Substring(1, inner.Length - (inner.EndsWith('|') ? 2 : 1));
        return CellSeparator().Split(inner).Select(c => Inline(c.Trim())).ToList();
    }

    // Drops the Markdown markers: bold, code spans and the escaped pipe.
    private static string Inline(string text) =>
        text.Replace("**", "", StringComparison.Ordinal).Replace("`", "", StringComparison.Ordinal).Replace("\\|", "|", StringComparison.Ordinal);
}
