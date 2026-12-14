using Installo.Core.Diagnostics;

namespace Installo.Server.Language;

/// <summary>The JSON shape of a diagnostic in <c>installo/*</c> results.</summary>
internal static class DiagnosticJson
{
    /// <summary>
    /// Converts a diagnostic. <c>line</c> and <c>column</c> are 1-based as the parser reports them; <c>range</c> is the
    /// zero-based LSP range (UTF-16) and is present only when the text of the document is known.
    /// </summary>
    public static object ToDto(Diagnostic diagnostic, TextDocument? document, string docsBaseUrl) => new
    {
        code = diagnostic.Code,
        severity = diagnostic.Severity.ToString().ToLowerInvariant(),
        message = diagnostic.Message,
        file = diagnostic.Location?.File,
        line = diagnostic.Location?.Line,
        column = diagnostic.Location?.Column,
        range = document is not null && diagnostic.Location is { } location && location.Line > 0
            ? Lsp.ToJson(Lsp.RangeOf(location, document))
            : null,
        href = Lsp.DocumentationHref(docsBaseUrl, diagnostic.Code),
    };

    /// <summary>Converts a list of diagnostics.</summary>
    public static List<object> ToDtos(IEnumerable<Diagnostic> diagnostics, TextDocument? document, string docsBaseUrl) =>
        diagnostics.Select(d => ToDto(d, document, docsBaseUrl)).ToList();
}
