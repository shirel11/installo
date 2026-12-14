using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Installo.Core.Build.Ui;

/// <summary>
/// Small converter from Markdown or plain text to RTF, for license texts shown by the installer.
/// Supports headings (bold, larger), paragraphs, bullet lists, <c>**bold**</c> and links (shown as text plus address).
/// Everything else is shown as plain text. Backslash, braces and non-ASCII characters are escaped (<c>\uN?</c>).
/// </summary>
internal static partial class LicenseRtf
{
    private const string Header = @"{\rtf1\ansi\ansicpg1252\uc1\deff0{\fonttbl{\f0\fswiss\fcharset0 Segoe UI;}}\viewkind4\f0\fs20" + "\n";

    [GeneratedRegex(@"^(?<hashes>#{1,6})\s+(?<text>.*?)\s*#*\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex HeadingPattern();

    [GeneratedRegex(@"^\s*[-*+]\s+(?<text>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex BulletPattern();

    [GeneratedRegex(@"\[(?<text>[^\]]+)\]\((?<url>[^)\s]+)\)", RegexOptions.CultureInvariant)]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"\*\*(?<text>.+?)\*\*|__(?<text2>.+?)__", RegexOptions.CultureInvariant)]
    private static partial Regex BoldPattern();

    /// <summary>Converts Markdown text to a complete RTF document.</summary>
    public static string FromMarkdown(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var sb = new StringBuilder(Header);
        var paragraph = new List<string>();
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            var heading = HeadingPattern().Match(line);
            var bullet = BulletPattern().Match(line);
            if (heading.Success || bullet.Success || line.Length == 0)
            {
                Flush(sb, paragraph);
            }

            if (heading.Success)
            {
                var size = heading.Groups["hashes"].Length switch { 1 => 36, 2 => 30, _ => 26 };
                sb.Append(CultureInfo.InvariantCulture, $"\\pard\\sb120\\sa120\\b\\fs{size} ").Append(Inline(heading.Groups["text"].Value, bold: false))
                    .Append("\\b0\\fs20\\par\n");
            }
            else if (bullet.Success)
            {
                sb.Append(@"\pard\fi-280\li560\sa60 \u8226?\tab ").Append(Inline(bullet.Groups["text"].Value, bold: true)).Append("\\par\n");
            }
            else if (line.Length > 0)
            {
                paragraph.Add(line.Trim());
            }
        }

        Flush(sb, paragraph);
        return sb.Append('}').ToString();
    }

    /// <summary>Converts plain text to a complete RTF document, one RTF paragraph per line.</summary>
    public static string FromPlainText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var sb = new StringBuilder(Header);
        foreach (var line in text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').TrimEnd('\n').Split('\n'))
        {
            sb.Append(@"\pard ").Append(Escape(line.TrimEnd())).Append("\\par\n");
        }

        return sb.Append('}').ToString();
    }

    /// <summary>Escapes text for RTF: <c>\ { }</c>, tabs and every non-ASCII UTF-16 unit as <c>\uN?</c>.</summary>
    public static string Escape(string text)
    {
        var sb = new StringBuilder(text.Length + 8);
        foreach (var c in text)
        {
            switch (c)
            {
                case '\\':
                    sb.Append(@"\\");
                    break;
                case '{':
                    sb.Append(@"\{");
                    break;
                case '}':
                    sb.Append(@"\}");
                    break;
                case '\t':
                    sb.Append(@"\tab ");
                    break;
                case < ' ':
                    break;
                case > '~':
                    sb.Append(CultureInfo.InvariantCulture, $"\\u{(short)c}?");
                    break;
                default:
                    sb.Append(c);
                    break;
            }
        }

        return sb.ToString();
    }

    private static void Flush(StringBuilder sb, List<string> paragraph)
    {
        if (paragraph.Count == 0)
        {
            return;
        }

        sb.Append(@"\pard\sa160 ").Append(Inline(string.Join(' ', paragraph), bold: true)).Append("\\par\n");
        paragraph.Clear();
    }

    /// <summary>Escapes inline text, turning links into "text (url)", dropping code ticks and optionally rendering **bold**.</summary>
    private static string Inline(string text, bool bold)
    {
        text = LinkPattern().Replace(text, m => $"{m.Groups["text"].Value} ({m.Groups["url"].Value})").Replace("`", "", StringComparison.Ordinal);
        if (!bold)
        {
            return Escape(text.Replace("**", "", StringComparison.Ordinal));
        }

        var sb = new StringBuilder();
        var last = 0;
        foreach (Match m in BoldPattern().Matches(text))
        {
            sb.Append(Escape(text[last..m.Index]));
            var inner = m.Groups["text"].Success ? m.Groups["text"].Value : m.Groups["text2"].Value;
            sb.Append(@"\b ").Append(Escape(inner)).Append(@"\b0 ");
            last = m.Index + m.Length;
        }

        sb.Append(Escape(text[last..]));
        return sb.ToString();
    }
}
