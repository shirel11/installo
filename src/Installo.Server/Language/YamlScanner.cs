namespace Installo.Server.Language;

/// <summary>One meaningful line of a YAML document, found by indentation only (it works on half typed text).</summary>
/// <param name="Index">Zero-based line number.</param>
/// <param name="DashCol">Column of the sequence dash, or null when the line does not start an item.</param>
/// <param name="KeyCol">Column where the key (or the scalar item) starts.</param>
/// <param name="Key">The key without quotes, or null for a scalar item or an item header.</param>
/// <param name="KeyLength">Length of the key text in the line (including quotes).</param>
/// <param name="ValueCol">Column where the value starts, or -1 when there is none.</param>
/// <param name="Value">Value text without trailing comment.</param>
/// <param name="HasColon">True when the line contains the key colon.</param>
internal sealed record YamlLine(int Index, int? DashCol, int KeyCol, string? Key, int KeyLength, int ValueCol, string Value, bool HasColon)
{
    /// <summary>Column of the first item or key: the sequence dash when present, otherwise the key.</summary>
    public int Indent => DashCol ?? KeyCol;
}

/// <summary>One step of a YAML path: a mapping key, or an item of a sequence.</summary>
/// <param name="Key">The key name, or null for a sequence item.</param>
internal readonly record struct PathSegment(string? Key)
{
    /// <summary>True for a sequence item.</summary>
    public bool IsItem => Key is null;
}

/// <summary>
/// A small indentation based reader of YAML structure. It is deliberately forgiving: the editor sends text while the
/// user is typing, when a real YAML parser would reject it, but completion and hover still need to know where they are.
/// </summary>
internal sealed class YamlScanner
{
    private readonly List<YamlLine> _lines = [];

    /// <summary>Scans the document.</summary>
    public YamlScanner(TextDocument document)
    {
        Document = document;
        var skipBelow = -1;
        for (var i = 0; i < document.LineCount; i++)
        {
            var line = ParseLine(i, document.Line(i));
            if (line is null)
            {
                continue;
            }

            if (skipBelow >= 0)
            {
                if (line.Indent > skipBelow)
                {
                    continue;
                }

                skipBelow = -1;
            }

            _lines.Add(line);
            if (line.HasColon && line.Value.Length > 0 && (line.Value[0] == '|' || line.Value[0] == '>'))
            {
                skipBelow = line.Indent;
            }
        }
    }

    /// <summary>The document that was scanned.</summary>
    public TextDocument Document { get; }

    /// <summary>The meaningful lines in order (blank lines, comments and block scalar bodies are left out).</summary>
    public IReadOnlyList<YamlLine> Lines => _lines;

    /// <summary>Parses the text of a single line. Returns null for blank lines and comments.</summary>
    public static YamlLine? ParseLine(int index, string text)
    {
        var col = 0;
        while (col < text.Length && text[col] == ' ')
        {
            col++;
        }

        if (col >= text.Length || text[col] == '#' || text[col] == '\t' && text.AsSpan(col).Trim().Length == 0)
        {
            return null;
        }

        if (text.AsSpan(col).StartsWith("---") || text.AsSpan(col).StartsWith("..."))
        {
            return null;
        }

        int? dash = null;
        if (text[col] == '-' && (col + 1 == text.Length || text[col + 1] == ' '))
        {
            dash = col;
            col++;
            while (col < text.Length && text[col] == ' ')
            {
                col++;
            }
        }

        var keyCol = col;
        if (keyCol >= text.Length)
        {
            return new YamlLine(index, dash, keyCol, null, 0, -1, "", false);
        }

        var colon = FindKeyColon(text, keyCol);
        if (colon < 0)
        {
            return new YamlLine(index, dash, keyCol, null, 0, keyCol, StripComment(text[keyCol..]).Trim(), false);
        }

        var rawKey = text[keyCol..colon].TrimEnd();
        var key = rawKey.Length >= 2 && (rawKey[0] == '"' || rawKey[0] == '\'') && rawKey[^1] == rawKey[0] ? rawKey[1..^1] : rawKey;
        var valueCol = colon + 1;
        while (valueCol < text.Length && text[valueCol] == ' ')
        {
            valueCol++;
        }

        var value = valueCol < text.Length ? StripComment(text[valueCol..]).TrimEnd() : "";
        return new YamlLine(index, dash, keyCol, key, rawKey.Length, value.Length == 0 ? -1 : valueCol, value, true);
    }

    /// <summary>
    /// The path of the mapping or sequence that contains a line which starts an item at <paramref name="dashCol"/>
    /// and/or a key at <paramref name="keyCol"/>, looking only at lines before <paramref name="lineIndex"/>.
    /// </summary>
    public List<PathSegment> ContainerPath(int lineIndex, int? dashCol, int keyCol)
    {
        var stack = new List<(int Indent, PathSegment Segment)>();
        foreach (var line in _lines)
        {
            if (line.Index >= lineIndex)
            {
                break;
            }

            Push(stack, line.DashCol, line.KeyCol, line.Key);
        }

        // The hypothetical line itself: apply it, then drop its own key.
        if (dashCol is { } dash)
        {
            PopForItem(stack, dash);
            stack.Add((dash, new PathSegment(null)));
        }

        while (stack.Count > 0 && stack[^1].Indent >= keyCol)
        {
            stack.RemoveAt(stack.Count - 1);
        }

        return stack.Select(s => s.Segment).ToList();
    }

    /// <summary>The path of the container of an existing line.</summary>
    public List<PathSegment> ContainerPath(YamlLine line) => ContainerPath(line.Index, line.DashCol, line.KeyCol);

    /// <summary>Keys already present in the same mapping as the given position (so they are not suggested again).</summary>
    public HashSet<string> SiblingKeys(int lineIndex, int keyCol)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var at = _lines.FindIndex(l => l.Index >= lineIndex);
        if (at < 0)
        {
            at = _lines.Count;
        }

        // Upwards, including the line that opened the item.
        for (var i = at - 1; i >= 0; i--)
        {
            var l = _lines[i];
            if (l.Index == lineIndex)
            {
                continue;
            }

            if (l.KeyCol < keyCol && l.DashCol is null)
            {
                break;
            }

            if (l.KeyCol == keyCol && l.Key is not null)
            {
                keys.Add(l.Key);
            }

            if (l.DashCol is not null && l.KeyCol <= keyCol)
            {
                break;
            }
        }

        // Downwards, until the mapping or the item ends.
        for (var i = at; i < _lines.Count; i++)
        {
            var l = _lines[i];
            if (l.Index == lineIndex)
            {
                continue;
            }

            if (l.Indent < keyCol || (l.DashCol is not null && l.DashCol < keyCol) || (l.DashCol is not null && l.KeyCol == keyCol))
            {
                break;
            }

            if (l.KeyCol == keyCol && l.Key is not null)
            {
                keys.Add(l.Key);
            }
        }

        return keys;
    }

    /// <summary>The line (if any) that starts at <paramref name="index"/>.</summary>
    public YamlLine? LineAt(int index) => _lines.Find(l => l.Index == index);

    private static void Push(List<(int Indent, PathSegment Segment)> stack, int? dashCol, int keyCol, string? key)
    {
        if (dashCol is { } dash)
        {
            PopForItem(stack, dash);
            stack.Add((dash, new PathSegment(null)));
            if (key is not null)
            {
                while (stack.Count > 0 && stack[^1].Indent >= keyCol)
                {
                    stack.RemoveAt(stack.Count - 1);
                }

                stack.Add((keyCol, new PathSegment(key)));
            }

            return;
        }

        while (stack.Count > 0 && stack[^1].Indent >= keyCol)
        {
            stack.RemoveAt(stack.Count - 1);
        }

        if (key is not null)
        {
            stack.Add((keyCol, new PathSegment(key)));
        }
    }

    private static void PopForItem(List<(int Indent, PathSegment Segment)> stack, int dash)
    {
        while (stack.Count > 0 && (stack[^1].Indent > dash || (stack[^1].Indent == dash && stack[^1].Segment.IsItem)))
        {
            stack.RemoveAt(stack.Count - 1);
        }
    }

    private static int FindKeyColon(string text, int from)
    {
        if (from >= text.Length)
        {
            return -1;
        }

        if (text[from] == '"' || text[from] == '\'')
        {
            var quote = text[from];
            var end = text.IndexOf(quote, from + 1);
            if (end < 0)
            {
                return -1;
            }

            var after = end + 1;
            while (after < text.Length && text[after] == ' ')
            {
                after++;
            }

            return after < text.Length && text[after] == ':' ? after : -1;
        }

        for (var i = from; i < text.Length; i++)
        {
            if (text[i] == '#' && i > from && text[i - 1] == ' ')
            {
                return -1;
            }

            if (text[i] == ':' && (i + 1 == text.Length || text[i + 1] == ' '))
            {
                return i;
            }
        }

        return -1;
    }

    private static string StripComment(string text)
    {
        var inSingle = false;
        var inDouble = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\'' && !inDouble)
            {
                inSingle = !inSingle;
            }
            else if (c == '"' && !inSingle)
            {
                inDouble = !inDouble;
            }
            else if (c == '#' && !inSingle && !inDouble && (i == 0 || text[i - 1] == ' '))
            {
                return text[..i];
            }
        }

        return text;
    }
}
