using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Build;

/// <summary>Options for one MSI build.</summary>
/// <param name="OutputPath">Full path of the .msi to write. Overwritten if it exists.</param>
/// <param name="IntermediateDirectory">Scratch folder for cabinets and temp files. Created if missing.</param>
public sealed record BuildOptions(string OutputPath, string IntermediateDirectory);

/// <summary>Result of a build.</summary>
/// <param name="Success">True when the MSI was written and no error diagnostic was produced.</param>
/// <param name="OutputPath">The written MSI, or null on failure.</param>
/// <param name="Diagnostics">Everything found while building.</param>
public sealed record BuildResult(bool Success, string? OutputPath, IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>Turns an <see cref="InstalloProject"/> into an MSI package.</summary>
public static partial class MsiBuilder
{
    /// <summary>Builds the MSI. Never throws for user mistakes; they come back as diagnostics.</summary>
    public static BuildResult Build(InstalloProject project, BuildOptions options) =>
        throw new NotImplementedException("Wave 2: builder agent.");
}
