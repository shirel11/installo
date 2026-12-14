namespace Installo.Core.Diagnostics;

/// <summary>Severity of a <see cref="Diagnostic"/>.</summary>
public enum Severity
{
    /// <summary>Informational note.</summary>
    Info,
    /// <summary>Suspicious but the build can continue.</summary>
    Warning,
    /// <summary>The build must fail.</summary>
    Error,
}

/// <summary>A location inside a source file (1-based line and column).</summary>
public sealed record SourceLocation(string File, int Line, int Column)
{
    /// <inheritdoc />
    public override string ToString() => $"{File}({Line},{Column})";
}

/// <summary>A message produced by parsing, inference, building or linting.</summary>
/// <param name="Code">Stable code such as INS1001.</param>
/// <param name="Severity">How serious the problem is.</param>
/// <param name="Message">Human readable explanation, including how to fix it.</param>
/// <param name="Location">Where it was found, when known.</param>
public sealed record Diagnostic(string Code, Severity Severity, string Message, SourceLocation? Location = null)
{
    /// <inheritdoc />
    public override string ToString() =>
        $"{(Location is null ? "" : Location + ": ")}{Severity.ToString().ToLowerInvariant()} {Code}: {Message}";
}
