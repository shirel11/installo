using Installo.Core.Diagnostics;

namespace Installo.Core.Signing;

/// <summary>
/// The correct signing order for a build:
/// <list type="number">
/// <item>Sign every PE inside the package (<see cref="SignBeforePackaging"/>), before the files are compressed into the CAB.</item>
/// <item>Build the MSI from the signed files.</item>
/// <item>Sign the MSI (<see cref="SignPackage"/>).</item>
/// <item>Only now compute hashes (SHA256 for winget, Intune detection, manifests). Signing rewrites the file, so a hash taken earlier is wrong.</item>
/// </list>
/// </summary>
public static class SigningPipeline
{
    private static readonly HashSet<string> PeExtensions = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".dll", ".sys", ".ocx" };

    /// <summary>
    /// Step 1: signs PE files (.exe, .dll, .sys, .ocx) that are about to be packaged. Files that already carry a
    /// signature (for example third party binaries) are left alone. Must run before the MSI/CAB is built.
    /// </summary>
    public static IReadOnlyList<Diagnostic> SignBeforePackaging(IEnumerable<string> files, SigningOptions options)
    {
        if (options.Provider == SigningProvider.None)
        {
            return [];
        }

        List<string> toSign = files
            .Where(f => PeExtensions.Contains(Path.GetExtension(f)) && File.Exists(f))
            .Where(f => SignatureInspector.GetStatus(f).Status == SignatureStatus.Unsigned)
            .ToList();
        return toSign.Count == 0 ? [] : new CodeSigner().Sign(toSign, options);
    }

    /// <summary>
    /// Step 3: signs the finished MSI. Compute winget/Intune hashes only after this call returns without errors.
    /// </summary>
    public static IReadOnlyList<Diagnostic> SignPackage(string msiPath, SigningOptions options) =>
        options.Provider == SigningProvider.None ? [] : new CodeSigner().Sign([msiPath], options);
}
