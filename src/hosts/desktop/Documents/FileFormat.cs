using System.Text;

namespace Installo.Studio.Documents;

/// <summary>
/// Encoding, byte order mark and line ending style of a file on disk, so a save writes the file back the way
/// it was read.
/// </summary>
internal sealed record FileFormat(Encoding Encoding, bool HasBom, string LineEnding)
{
    /// <summary>The format of a new file: UTF-8 without BOM and CRLF.</summary>
    public static FileFormat Default { get; } = new(new UTF8Encoding(false), false, "\r\n");

    /// <summary>Decodes file bytes and detects the format. The returned text uses LF line endings only.</summary>
    public static (string Text, FileFormat Format) Decode(byte[] bytes)
    {
        Encoding encoding;
        int bomLength = 0;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            encoding = new UTF8Encoding(false);
            bomLength = 3;
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            encoding = new UnicodeEncoding(false, false);
            bomLength = 2;
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            encoding = new UnicodeEncoding(true, false);
            bomLength = 2;
        }
        else
        {
            encoding = new UTF8Encoding(false, throwOnInvalidBytes: true);
        }

        string raw;
        try
        {
            raw = encoding.GetString(bytes, bomLength, bytes.Length - bomLength);
        }
        catch (DecoderFallbackException)
        {
            // Not valid UTF-8: keep every byte by reading it as Latin-1 (and writing it back as Latin-1).
            encoding = Encoding.Latin1;
            raw = encoding.GetString(bytes);
        }

        string lineEnding = DetectLineEnding(raw);
        return (NormalizeToLf(raw), new FileFormat(encoding, bomLength > 0, lineEnding));
    }

    /// <summary>Encodes LF-only text back to bytes with this format's line endings and BOM.</summary>
    public byte[] Encode(string lfText)
    {
        string text = LineEnding == "\n" ? lfText : lfText.Replace("\n", LineEnding, StringComparison.Ordinal);
        byte[] body = Encoding.GetBytes(text);
        if (!HasBom)
        {
            return body;
        }

        byte[] preamble = Encoding.CodePage switch
        {
            1200 => [0xFF, 0xFE],
            1201 => [0xFE, 0xFF],
            _ => [0xEF, 0xBB, 0xBF],
        };

        byte[] result = new byte[preamble.Length + body.Length];
        preamble.CopyTo(result, 0);
        body.CopyTo(result, preamble.Length);
        return result;
    }

    /// <summary>Converts CRLF and lone CR to LF.</summary>
    public static string NormalizeToLf(string text) =>
        text.Contains('\r') ? text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n') : text;

    /// <summary>The dominant line ending of the text: CRLF when most line breaks are CRLF, else LF (CRLF for no breaks).</summary>
    public static string DetectLineEnding(string text)
    {
        int crlf = 0;
        int lf = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                if (i > 0 && text[i - 1] == '\r')
                {
                    crlf++;
                }
                else
                {
                    lf++;
                }
            }
        }

        if (crlf == 0 && lf == 0)
        {
            return Default.LineEnding;
        }

        return crlf >= lf ? "\r\n" : "\n";
    }
}
