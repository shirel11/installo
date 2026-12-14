namespace Installo.Server.Language;

/// <summary>A zero-based LSP position. <see cref="Character"/> counts UTF-16 code units, exactly like a .NET string index.</summary>
/// <param name="Line">Zero-based line.</param>
/// <param name="Character">Zero-based UTF-16 code unit offset inside the line.</param>
public readonly record struct TextPosition(int Line, int Character);

/// <summary>A zero-based LSP range (end exclusive).</summary>
/// <param name="Start">First position.</param>
/// <param name="End">Position after the last character.</param>
public readonly record struct TextRange(TextPosition Start, TextPosition End);

/// <summary>The text of one open document with line indexing. Lines end with LF, CRLF or a lone CR.</summary>
public sealed class TextDocument
{
    private readonly List<(int Start, int Length)> _lines = [];

    /// <summary>Creates the document and indexes its lines.</summary>
    public TextDocument(string text, int version = 0)
    {
        Text = text;
        Version = version;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n' || text[i] == '\r')
            {
                _lines.Add((start, i - start));
                if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                start = i + 1;
            }
        }

        _lines.Add((start, text.Length - start));
    }

    /// <summary>The full text.</summary>
    public string Text { get; }

    /// <summary>Client supplied version number.</summary>
    public int Version { get; }

    /// <summary>Number of lines (always at least 1).</summary>
    public int LineCount => _lines.Count;

    /// <summary>The text of a line without its line break; empty for an out of range line.</summary>
    public string Line(int index) =>
        index >= 0 && index < _lines.Count ? Text.Substring(_lines[index].Start, _lines[index].Length) : "";

    /// <summary>Converts a position to a string offset, clamping to the line and the document as LSP requires.</summary>
    public int OffsetAt(TextPosition position)
    {
        if (position.Line < 0)
        {
            return 0;
        }

        if (position.Line >= _lines.Count)
        {
            return Text.Length;
        }

        var (start, length) = _lines[position.Line];
        return start + Math.Clamp(position.Character, 0, length);
    }

    /// <summary>Converts a string offset to a position.</summary>
    public TextPosition PositionAt(int offset)
    {
        offset = Math.Clamp(offset, 0, Text.Length);
        var lo = 0;
        var hi = _lines.Count - 1;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (_lines[mid].Start <= offset)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return new TextPosition(lo, Math.Min(offset - _lines[lo].Start, _lines[lo].Length));
    }

    /// <summary>Applies LSP content changes (a range or a full replacement) and returns the new document.</summary>
    public TextDocument Apply(IEnumerable<(TextRange? Range, string Text)> changes, int version)
    {
        var current = this;
        foreach (var (range, text) in changes)
        {
            if (range is not { } r)
            {
                current = new TextDocument(text, version);
                continue;
            }

            var from = current.OffsetAt(r.Start);
            var to = Math.Max(from, current.OffsetAt(r.End));
            current = new TextDocument(string.Concat(current.Text.AsSpan(0, from), text, current.Text.AsSpan(to)), version);
        }

        return current.Version == version ? current : new TextDocument(current.Text, version);
    }
}
