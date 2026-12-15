using System.Text.RegularExpressions;
using Installo.Core.Diagnostics;
using Installo.Server.Language;

namespace Installo.Server.Operations;

/// <summary>One text change of a quick fix: replace <see cref="Range"/> with <see cref="NewText"/>. An empty range inserts.</summary>
/// <param name="Range">Zero-based LSP range (UTF-16, end exclusive).</param>
/// <param name="NewText">The replacement text.</param>
internal readonly record struct QuickFixEdit(TextRange Range, string NewText);

/// <summary>A mechanical fix for one diagnostic.</summary>
/// <param name="Code">The diagnostic code that it fixes.</param>
/// <param name="Title">Short text for a menu.</param>
/// <param name="Diagnostic">The diagnostic that it answers.</param>
/// <param name="Edits">The edits, which do not overlap.</param>
internal sealed record QuickFix(string Code, string Title, Diagnostic Diagnostic, IReadOnlyList<QuickFixEdit> Edits);

/// <summary>What a fix provider can see: the document, one diagnostic and where it points.</summary>
/// <param name="Document">The text that the diagnostic was computed for.</param>
/// <param name="Diagnostic">The diagnostic.</param>
/// <param name="Token">The token at the diagnostic location (a key or a value), as the editor would underline it.</param>
internal sealed record QuickFixContext(TextDocument Document, Diagnostic Diagnostic, TextRange Token)
{
    /// <summary>The text of <see cref="Token"/>.</summary>
    public string TokenText => Document.Text[Document.OffsetAt(Token.Start)..Document.OffsetAt(Token.End)];

    /// <summary>The line break that the document uses (CRLF when it has one, else LF).</summary>
    public string NewLine => Document.Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
}

/// <summary>
/// Quick fixes for the diagnostics of an installo.yaml. To add a fix, write a method that takes a <see cref="QuickFixContext"/> and returns
/// fixes (none when the case is not obvious), and register it by diagnostic code in <see cref="Providers"/>. Nothing else needs to change.
/// A fix is offered only when it is mechanical and safe: where a choice is needed (for example a missing source folder) no fix is offered.
/// </summary>
internal static partial class QuickFixes
{
    private delegate IEnumerable<QuickFix> Provider(QuickFixContext context);

    // The one place to register fixes: diagnostic code -> provider.
    private static readonly Dictionary<string, Provider> Providers = new(StringComparer.Ordinal)
    {
        ["INS1002"] = UnknownKey,
        ["INS1003"] = MissingRequiredField,
        ["INS1006"] = InvalidGuid,
        ["INS1010"] = MissingUpgradeCode,
        ["INS1137"] = UnknownReference,
        ["INS1138"] = UnknownReference,
    };

    // Placeholders for required fields, by the path in the message ("Missing required field 'product.name'").
    private static readonly Dictionary<string, string> Placeholders = new(StringComparer.Ordinal)
    {
        ["product.name"] = "\"My Product\"",
        ["product.manufacturer"] = "\"My Company\"",
        ["product.version"] = "1.0.0",
        ["files[].source"] = "./publish",
    };

    [GeneratedRegex(@"Did you mean '(?<key>[^']+)'\?")]
    private static partial Regex DidYouMean();

    [GeneratedRegex(@"Unknown (?:asset|text) '(?<name>[^']*)'")]
    private static partial Regex UnknownName();

    [GeneratedRegex(@"Missing required field '(?<path>[^']+)'")]
    private static partial Regex MissingField();

    [GeneratedRegex(@"[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}")]
    private static partial Regex GuidText();

    /// <summary>The diagnostic codes that have a provider.</summary>
    public static IReadOnlyCollection<string> SupportedCodes => Providers.Keys;

    /// <summary>The fixes for the diagnostics of <paramref name="document"/>. Diagnostics without a location or without a provider give none.</summary>
    public static IReadOnlyList<QuickFix> For(TextDocument document, IEnumerable<Diagnostic> diagnostics)
    {
        var result = new List<QuickFix>();
        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Location is not { Line: > 0 } location || !Providers.TryGetValue(diagnostic.Code, out var provider))
            {
                continue;
            }

            var context = new QuickFixContext(document, diagnostic, Lsp.RangeOf(location, document));
            result.AddRange(provider(context));
        }

        return result;
    }

    // INS1002: a key that is not part of the format, with a close match in the message: rename it.
    private static IEnumerable<QuickFix> UnknownKey(QuickFixContext c)
    {
        if (DidYouMean().Match(c.Diagnostic.Message) is not { Success: true } match)
        {
            yield break;
        }

        var key = match.Groups["key"].Value;
        yield return new QuickFix(c.Diagnostic.Code, $"Rename '{c.TokenText}' to '{key}'", c.Diagnostic, [new QuickFixEdit(c.Token, key)]);
    }

    // INS1137 and INS1138: ${asset:name} or ${text:key} names something that is not declared, with a close match in the message:
    // replace the name inside the reference (the token is the whole value, which may hold several references).
    private static IEnumerable<QuickFix> UnknownReference(QuickFixContext c)
    {
        if (DidYouMean().Match(c.Diagnostic.Message) is not { Success: true } match || UnknownName().Match(c.Diagnostic.Message) is not { Success: true } unknown)
        {
            yield break;
        }

        var kind = c.Diagnostic.Code == "INS1137" ? "asset" : "text";
        var token = c.TokenText;
        var wrong = unknown.Groups["name"].Value;
        var at = token.IndexOf("${" + kind + ":" + wrong + "}", StringComparison.OrdinalIgnoreCase);
        if (at < 0)
        {
            yield break;
        }

        var right = match.Groups["key"].Value;
        var fixedToken = token[..at] + "${" + kind + ":" + right + "}" + token[(at + kind.Length + wrong.Length + 4)..];
        yield return new QuickFix(c.Diagnostic.Code, $"Change '{wrong}' to '{right}'", c.Diagnostic, [new QuickFixEdit(c.Token, fixedToken)]);
    }

    // INS1010: product.upgradeCode is missing: insert one as the first line of the product mapping.
    private static IEnumerable<QuickFix> MissingUpgradeCode(QuickFixContext c)
    {
        var guid = GuidText().Match(c.Diagnostic.Message) is { Success: true } m ? m.Value.ToUpperInvariant() : Guid.NewGuid().ToString().ToUpperInvariant();
        return InsertKey(c, "upgradeCode", guid, "Add a new upgradeCode");
    }

    // INS1006: a value that is not a GUID: replace it with a new one (keeping quotes when the value had them).
    private static IEnumerable<QuickFix> InvalidGuid(QuickFixContext c)
    {
        var guid = GuidText().Match(c.Diagnostic.Message) is { Success: true } m ? m.Value.ToUpperInvariant() : Guid.NewGuid().ToString().ToUpperInvariant();
        var quoted = c.TokenText.Length > 0 && c.TokenText[0] is '"' or '\'';
        yield return new QuickFix(c.Diagnostic.Code, "Replace with a new GUID", c.Diagnostic, [new QuickFixEdit(c.Token, quoted ? $"\"{guid}\"" : guid)]);
    }

    // INS1003: a required field is missing and there is a safe placeholder: insert it.
    private static IEnumerable<QuickFix> MissingRequiredField(QuickFixContext c)
    {
        if (MissingField().Match(c.Diagnostic.Message) is not { Success: true } match || !Placeholders.TryGetValue(match.Groups["path"].Value, out var placeholder))
        {
            return [];
        }

        var path = match.Groups["path"].Value;
        var key = path[(path.LastIndexOf('.') + 1)..];
        return InsertKey(c, key, placeholder, $"Add the missing '{key}' with a placeholder");
    }

    /// <summary>
    /// Inserts <c>key: value</c> into the block mapping whose first key starts at the diagnostic location. A plain mapping gets the new line
    /// before its first key. A mapping that is a sequence item (<c>- name: x</c>) gets it after the first line, when that line is a complete
    /// entry. A flow mapping gets no fix.
    /// </summary>
    private static IEnumerable<QuickFix> InsertKey(QuickFixContext c, string key, string value, string title)
    {
        var doc = c.Document;
        var line = c.Token.Start.Line;
        var column = c.Token.Start.Character;
        var text = doc.Line(line);
        if (column > text.Length)
        {
            yield break;
        }

        var prefix = text[..column];
        var indent = new string(' ', column);
        if (prefix.Trim().Length == 0)
        {
            yield return Make(c, title, new QuickFixEdit(new TextRange(new TextPosition(line, 0), new TextPosition(line, 0)), $"{indent}{key}: {value}{c.NewLine}"));
            yield break;
        }

        if (prefix.TrimEnd().EndsWith('-') && prefix.Trim() == "-")
        {
            var next = line + 1;
            while (next < doc.LineCount && doc.Line(next).Trim().Length == 0)
            {
                next++;
            }

            var nextIndent = next < doc.LineCount ? doc.Line(next).Length - doc.Line(next).TrimStart().Length : 0;
            var complete = next >= doc.LineCount || nextIndent <= column - 2 || (nextIndent == column && !doc.Line(next).TrimStart().StartsWith('-'));
            if (complete && !text.TrimEnd().EndsWith(':'))
            {
                var end = new TextPosition(line, text.Length);
                yield return Make(c, title, new QuickFixEdit(new TextRange(end, end), $"{c.NewLine}{indent}{key}: {value}"));
            }
        }
    }

    private static QuickFix Make(QuickFixContext c, string title, QuickFixEdit edit) => new(c.Diagnostic.Code, title, c.Diagnostic, [edit]);
}
