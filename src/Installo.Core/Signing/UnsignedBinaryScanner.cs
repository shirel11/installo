using Installo.Core.Diagnostics;

namespace Installo.Core.Signing;

/// <summary>Lint step that warns about unsigned PE files that are about to be packaged.</summary>
public static class UnsignedBinaryScanner
{
    private static readonly HashSet<string> PeExtensions = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".dll", ".sys", ".ocx" };

    /// <summary>Returns an INS5101 warning for every existing PE file that has no Authenticode signature.</summary>
    public static IReadOnlyList<Diagnostic> Scan(IEnumerable<string> files)
    {
        var result = new List<Diagnostic>();
        foreach (string file in files)
        {
            if (!PeExtensions.Contains(Path.GetExtension(file)) || !File.Exists(file))
            {
                continue;
            }

            if (SignatureInspector.GetStatus(file).Status == SignatureStatus.Unsigned)
            {
                result.Add(new Diagnostic("INS5101", Severity.Warning,
                    $"'{file}' is not Authenticode signed. Sign it before packaging so AppLocker, WDAC and SmartScreen trust it."));
            }
        }

        return result;
    }
}
