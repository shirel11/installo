using System.Text.RegularExpressions;

namespace Installo.Core.Authoring;

/// <summary>What is known about one diagnostic code.</summary>
/// <param name="Code">The code, for example <c>INS1002</c>.</param>
/// <param name="Severity"><c>error</c>, <c>warning</c> or <c>info</c> as documented, or null for codes without a fixed severity.</param>
/// <param name="Meaning">The documented meaning.</param>
/// <param name="Area">The area of the code, from the range table of <c>docs/diagnostics.md</c> (for example "Parsing and schema").</param>
/// <param name="Anchor">Anchor in <c>docs/diagnostics.md</c> (the lower case code).</param>
public sealed record DiagnosticExplanation(string Code, string? Severity, string Meaning, string Area, string Anchor);

/// <summary>Looks up the documented meaning of a diagnostic code. The data is <c>docs/diagnostics.md</c>, embedded in this assembly.</summary>
public static partial class DiagnosticCatalog
{
    private const string ResourceName = "Installo.Core.Authoring.diagnostics.md";
    private static readonly Lazy<IReadOnlyDictionary<string, DiagnosticExplanation>> Entries = new(Load);

    [GeneratedRegex(@"^\|\s*(?:<a id=""[^""]*""></a>)?`(?<code>INS\d{4})`\s*\|\s*(?<severity>[^|]*?)\s*\|\s*(?<meaning>.*?)\s*\|\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Row();

    [GeneratedRegex(@"^##\s+(?<prefix>INS\d+x+):\s*(?<area>.+?)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Heading();

    /// <summary>Every documented code.</summary>
    public static IEnumerable<DiagnosticExplanation> All => Entries.Value.Values;

    /// <summary>Finds a code (case insensitive, for example <c>ins1002</c>); null when it is not documented.</summary>
    public static DiagnosticExplanation? Find(string code) =>
        Entries.Value.TryGetValue(code.Trim().ToUpperInvariant(), out var entry) ? entry : null;

    /// <summary>Parses the markdown tables of <c>docs/diagnostics.md</c>. Exposed for tests.</summary>
    internal static IReadOnlyDictionary<string, DiagnosticExplanation> Parse(string markdown)
    {
        var map = new Dictionary<string, DiagnosticExplanation>(StringComparer.Ordinal);
        var area = "";
        foreach (var raw in markdown.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (Heading().Match(line) is { Success: true } heading)
            {
                area = heading.Groups["area"].Value;
                continue;
            }

            if (Row().Match(line) is not { Success: true } row)
            {
                continue;
            }

            var code = row.Groups["code"].Value;
            var severity = row.Groups["severity"].Value.Trim().ToLowerInvariant();
            map[code] = new DiagnosticExplanation(
                code,
                severity is "error" or "warning" or "info" ? severity : null,
                row.Groups["meaning"].Value,
                area,
                code.ToLowerInvariant());
        }

        return map;
    }

    private static IReadOnlyDictionary<string, DiagnosticExplanation> Load()
    {
        using var stream = typeof(DiagnosticCatalog).Assembly.GetManifestResourceStream(ResourceName);
        if (stream is null)
        {
            return new Dictionary<string, DiagnosticExplanation>();
        }

        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }
}
