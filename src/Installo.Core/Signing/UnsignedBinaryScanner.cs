using Installo.Core.Diagnostics;

namespace Installo.Core.Signing;

/// <summary>Lint step that warns about unsigned PE files that are about to be packaged.</summary>
public static class UnsignedBinaryScanner
{
    private static readonly HashSet<string> PeExtensions = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".dll", ".sys", ".ocx" };

    /// <summary>Most file names a warning lists; the rest is only counted.</summary>
    private const int MaxListed = 3;

    /// <summary>Returns one INS5101 warning when existing PE files have no Authenticode signature: the count and the first few names.</summary>
    public static IReadOnlyList<Diagnostic> Scan(IEnumerable<string> files)
    {
        var unsigned = new List<string>();
        foreach (string file in files)
        {
            if (!PeExtensions.Contains(Path.GetExtension(file)) || !File.Exists(file))
            {
                continue;
            }

            if (SignatureInspector.GetStatus(file).Status == SignatureStatus.Unsigned)
            {
                unsigned.Add(file);
            }
        }

        if (unsigned.Count == 0)
        {
            return [];
        }

        var names = string.Join(", ", unsigned.Take(MaxListed).Select(f => $"'{f}'"));
        var more = unsigned.Count > MaxListed ? $" and {unsigned.Count - MaxListed} more" : "";
        var subject = unsigned.Count == 1 ? $"{names} is not Authenticode signed." : $"{unsigned.Count} files are not Authenticode signed: {names}{more}.";
        return [new Diagnostic(SigningCodes.UnsignedBinary, Severity.Warning, subject + " Sign them before packaging so AppLocker, WDAC and SmartScreen trust them.")];
    }
}
