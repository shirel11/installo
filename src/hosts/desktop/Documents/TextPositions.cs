namespace Installo.Studio.Documents;

/// <summary>Conversions between UTF-16 offsets and line/column positions.</summary>
internal static class TextPositions
{
    /// <summary>One-based line and column of a UTF-16 offset in LF-only text. Offsets outside the text are clamped.</summary>
    public static (int Line, int Column) LineAndColumn(string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        int line = 1;
        int lineStart = 0;
        for (int i = 0; i < offset; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        return (line, offset - lineStart + 1);
    }
}
