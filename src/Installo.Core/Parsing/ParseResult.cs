using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Parsing;

/// <summary>Outcome of parsing: the project (null when there are errors) and every diagnostic found.</summary>
public sealed record ParseResult(InstalloProject? Project, IReadOnlyList<Diagnostic> Diagnostics)
{
    /// <summary>True when at least one diagnostic is an error.</summary>
    public bool HasErrors => Diagnostics.Any(d => d.Severity == Severity.Error);
}
