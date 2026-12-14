using Installo.Core.Diagnostics;

namespace Installo.Core.Validation;

/// <summary>Runs Microsoft's ICE validation (darice.cub) against a built MSI.</summary>
public static partial class IceValidator
{
    /// <summary>Validates <paramref name="msiPath"/> and returns ICE errors and warnings as diagnostics.</summary>
    /// <param name="msiPath">The package to validate. It is not modified (a temp copy is used).</param>
    /// <param name="cubPath">Path to darice.cub, or null to locate it automatically.</param>
    public static IReadOnlyList<Diagnostic> Validate(string msiPath, string? cubPath = null) =>
        throw new NotImplementedException("Wave 2: ICE validator agent.");
}
