using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Server.Language;

/// <summary>The result of parsing and fast linting one document.</summary>
/// <param name="Project">The parsed project, or null when there are errors.</param>
/// <param name="Diagnostics">Parser diagnostics plus fast lint findings.</param>
public sealed record AnalysisResult(InstalloProject? Project, IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>Parses a document and runs the cheap checks that are safe to repeat on every keystroke.</summary>
public static class DocumentAnalyzer
{
    /// <summary>
    /// Parser diagnostics plus, when the project parses, the source file problems found by resolving the file sets
    /// (a missing source folder, a glob that matches nothing). Nothing is written to disk and no binary is opened.
    /// </summary>
    public static AnalysisResult Analyze(string text, string filePath, CancellationToken cancellationToken = default)
    {
        var diagnostics = new List<Diagnostic>();
        ParseResult parse;
        try
        {
            parse = ProjectLoader.LoadText(text, filePath, ParseOptions.ForEditor);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            diagnostics.Add(new Diagnostic(ParseCodes.YamlSyntax, Severity.Error, "The file could not be parsed: " + ex.Message));
            return new AnalysisResult(null, diagnostics);
        }

        diagnostics.AddRange(parse.Diagnostics);
        cancellationToken.ThrowIfCancellationRequested();
        if (parse is { Project: { } project, HasErrors: false })
        {
            try
            {
                MsiBuilder.ResolveSourceFiles(project, out var harvest);
                diagnostics.AddRange(harvest.Where(h => diagnostics.All(d => d.Code != h.Code || d.Message != h.Message)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                // Fast lint is best effort: the real build reports the same problem with full detail.
            }
        }

        return new AnalysisResult(parse.Project, diagnostics);
    }
}
