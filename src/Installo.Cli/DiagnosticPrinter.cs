using System.Text.Json;
using Installo.Core.Diagnostics;

namespace Installo.Cli;

/// <summary>Formats diagnostics as MSBuild style text or as JSON.</summary>
public sealed class DiagnosticPrinter
{
    private const string Reset = "\u001b[0m";
    private const string Red = "\u001b[31m";
    private const string Yellow = "\u001b[33m";
    private const string Cyan = "\u001b[36m";
    private const string Green = "\u001b[32m";

    private readonly bool _color;
    private readonly string _baseDirectory;

    /// <summary>Creates a printer.</summary>
    /// <param name="color">True to emit ANSI colors for the severity word.</param>
    /// <param name="baseDirectory">Paths inside this folder are shown relative to it.</param>
    public DiagnosticPrinter(bool color, string baseDirectory)
    {
        _color = color;
        _baseDirectory = baseDirectory;
    }

    /// <summary>Formats one diagnostic as <c>path(line,col): error INS1002: message</c>.</summary>
    public string FormatText(Diagnostic d)
    {
        var severity = d.Severity.ToString().ToLowerInvariant();
        var colored = Paint(severity, d.Severity switch
        {
            Severity.Error => Red,
            Severity.Warning => Yellow,
            _ => Cyan,
        });
        var where = d.Location is null ? "" : $"{LocationText(d.Location)}: ";
        return $"{where}{colored} {d.Code}: {d.Message}";
    }

    /// <summary>Writes each diagnostic on its own line.</summary>
    public void WriteText(TextWriter writer, IEnumerable<Diagnostic> diagnostics)
    {
        foreach (var d in diagnostics)
            writer.WriteLine(FormatText(d));
    }

    /// <summary>Writes the diagnostics as an indented JSON array.</summary>
    public void WriteJson(TextWriter writer, IEnumerable<Diagnostic> diagnostics)
    {
        var items = diagnostics.Select(d => new
        {
            code = d.Code,
            severity = d.Severity.ToString().ToLowerInvariant(),
            message = d.Message,
            file = d.Location is null ? null : RelativePath(d.Location.File),
            line = d.Location?.Line,
            column = d.Location?.Column,
        });
        writer.WriteLine(JsonSerializer.Serialize(items, new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Colors a success message green when colors are on.</summary>
    public string Success(string text) => Paint(text, Green);

    /// <summary>Colors a failure message red when colors are on.</summary>
    public string Failure(string text) => Paint(text, Red);

    /// <summary>Returns <paramref name="path"/> relative to the base folder when it lies inside it.</summary>
    public string RelativePath(string path)
    {
        if (!Path.IsPathRooted(path))
            return path;
        var relative = Path.GetRelativePath(_baseDirectory, path);
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? path : relative;
    }

    /// <summary>Counts of errors and warnings, for summary lines.</summary>
    public static string Counts(IReadOnlyCollection<Diagnostic> diagnostics, bool warningsAreErrors = false)
    {
        var warnings = diagnostics.Count(d => d.Severity == Severity.Warning);
        var errors = diagnostics.Count(d => d.Severity == Severity.Error) + (warningsAreErrors ? warnings : 0);
        var w = $"{warnings} warning{(warnings == 1 ? "" : "s")}";
        return errors == 0 ? w : $"{errors} error{(errors == 1 ? "" : "s")}, {w}";
    }

    private string LocationText(SourceLocation l) => $"{RelativePath(l.File)}({l.Line},{l.Column})";

    private string Paint(string text, string color) => _color ? color + text + Reset : text;
}
