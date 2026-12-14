using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Installo.Core.Ids;

/// <summary>
/// Produces collision-free 8.3 short names for the MSI <c>short|long</c> file name format.
/// Use one instance per directory.
/// </summary>
public sealed partial class ShortNameGenerator
{
    private readonly HashSet<string> _used = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _results = new(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"^[A-Za-z0-9!#$%&'()\-@^_`{}~]{1,8}(\.[A-Za-z0-9!#$%&'()\-@^_`{}~]{1,3})?$")]
    private static partial Regex ShortNamePattern();

    /// <summary>True when the name already is a valid 8.3 name (no short form needed).</summary>
    public static bool IsValidShortName(string name) => ShortNamePattern().IsMatch(name);

    /// <summary>
    /// Returns the MSI file name for <paramref name="longName"/>: the name itself when it is already a valid 8.3 name,
    /// otherwise <c>SHORT~1.EXT|longName</c>. Adding the same name again returns the same result.
    /// </summary>
    public string Add(string longName)
    {
        ArgumentException.ThrowIfNullOrEmpty(longName);
        if (_results.TryGetValue(longName, out var existing))
        {
            return existing;
        }

        string result;
        if (IsValidShortName(longName) && _used.Add(longName))
        {
            result = longName;
        }
        else
        {
            result = Generate(longName) + "|" + longName;
        }

        _results[longName] = result;
        return result;
    }

    /// <summary>
    /// Assigns names for a whole directory at once. The result does not depend on input order: names that are already
    /// valid 8.3 keep their name, the others get a short name derived from a hash of the long name.
    /// </summary>
    public static IReadOnlyDictionary<string, string> AssignAll(IEnumerable<string> longNames)
    {
        var distinct = longNames.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var generator = new ShortNameGenerator();
        foreach (var name in distinct.Where(IsValidShortName).OrderBy(n => n, StringComparer.Ordinal))
        {
            generator.Add(name);
        }

        foreach (var name in distinct.Where(n => !IsValidShortName(n)).OrderBy(n => n, StringComparer.Ordinal))
        {
            generator.Add(name);
        }

        return distinct.ToDictionary(n => n, n => generator._results[n], StringComparer.OrdinalIgnoreCase);
    }

    private string Generate(string longName)
    {
        var dot = longName.LastIndexOf('.');
        var stem = dot > 0 ? longName[..dot] : longName;
        var ext = dot > 0 ? longName[(dot + 1)..] : "";

        var prefix = Clean(stem, 2);
        if (prefix.Length == 0)
        {
            prefix = "_";
        }

        var extension = Clean(ext, 3);
        var suffix = extension.Length == 0 ? "" : "." + extension;
        var lower = longName.ToLowerInvariant();

        for (var attempt = 0; attempt < 1000; attempt++)
        {
            var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(attempt == 0 ? lower : lower + "#" + attempt)))[..4];
            var candidate = prefix + hash + "~1" + suffix;
            if (_used.Add(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException($"Could not find a free 8.3 short name for '{longName}'.");
    }

    private static string Clean(string text, int max)
    {
        var sb = new StringBuilder();
        foreach (var c in text.ToUpperInvariant())
        {
            if (sb.Length < max && IsValidShortName(c + ""))
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }
}
