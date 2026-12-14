using Installo.Core.Diagnostics;

namespace Installo.Server.Language;

/// <summary>Conversions between Installo types and LSP JSON shapes.</summary>
public static class Lsp
{
    /// <summary>LSP <c>DiagnosticSeverity</c>: Error 1, Warning 2, Information 3.</summary>
    public static int ToLspSeverity(Severity severity) => severity switch
    {
        Severity.Error => 1,
        Severity.Warning => 2,
        _ => 3,
    };

    /// <summary>The LSP JSON shape of a range.</summary>
    internal static object ToJson(TextRange range) => new
    {
        start = new { line = range.Start.Line, character = range.Start.Character },
        end = new { line = range.End.Line, character = range.End.Character },
    };

    /// <summary>Link to the documentation page of a diagnostic code, for example <c>.../docs/diagnostics.md#ins1002</c>.</summary>
    public static string DocumentationHref(string docsBaseUrl, string code) =>
        docsBaseUrl.TrimEnd('/') + "/docs/diagnostics.md#" + code.ToLowerInvariant();

    /// <summary>
    /// Converts a diagnostic to an LSP <c>Diagnostic</c>. The 1-based line and column of the parser become zero-based
    /// UTF-16 positions; the range covers the token that starts at that position.
    /// </summary>
    internal static object ToJson(Diagnostic diagnostic, TextDocument document, string docsBaseUrl)
    {
        var range = RangeOf(diagnostic.Location, document);
        return new
        {
            range = ToJson(range),
            severity = ToLspSeverity(diagnostic.Severity),
            code = diagnostic.Code,
            codeDescription = new { href = DocumentationHref(docsBaseUrl, diagnostic.Code) },
            source = "installo",
            message = diagnostic.Message,
        };
    }

    /// <summary>Range of the token at a 1-based source location; the first character of the document when unknown.</summary>
    internal static TextRange RangeOf(SourceLocation? location, TextDocument document)
    {
        if (location is null || location.Line < 1)
        {
            return new TextRange(new TextPosition(0, 0), new TextPosition(0, 0));
        }

        var line = Math.Min(location.Line - 1, document.LineCount - 1);
        var text = document.Line(line);
        var start = Math.Clamp(location.Column - 1, 0, text.Length);
        // Never start in the middle of a surrogate pair.
        if (start > 0 && start < text.Length && char.IsLowSurrogate(text[start]) && char.IsHighSurrogate(text[start - 1]))
        {
            start--;
        }

        return new TextRange(new TextPosition(line, start), new TextPosition(line, TokenEnd(text, start)));
    }

    private static int TokenEnd(string text, int start)
    {
        if (start >= text.Length)
        {
            return text.Length;
        }

        var i = start;
        if (text[i] == '"' || text[i] == '\'')
        {
            var close = text.IndexOf(text[i], i + 1);
            return close < 0 ? text.TrimEnd().Length : close + 1;
        }

        for (; i < text.Length; i++)
        {
            if (text[i] == ':' && (i + 1 == text.Length || text[i + 1] == ' '))
            {
                break;
            }

            if (text[i] == '#' && i > start && text[i - 1] == ' ')
            {
                break;
            }
        }

        var end = text.AsSpan(0, i).TrimEnd().Length;
        return Math.Max(end, Math.Min(start + 1, text.Length));
    }
}
