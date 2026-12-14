using System.Security.Cryptography;
using System.Text;

namespace Installo.Core.Ids;

/// <summary>Builds valid, unique and deterministic MSI Identifier values.</summary>
public static class MsiIdentifier
{
    /// <summary>Maximum length of an MSI Identifier.</summary>
    public const int MaxLength = 72;

    /// <summary>True when the text is a valid MSI Identifier (letter or underscore first, then letters, digits, '_' or '.').</summary>
    public static bool IsValid(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > MaxLength || !IsStart(text[0]))
        {
            return false;
        }

        foreach (var c in text)
        {
            if (!IsPart(c))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Creates an identifier from a hint. The first caller gets the sanitized hint; on a collision a short stable hash
    /// of the hint is appended. The result is added to <paramref name="used"/>.
    /// </summary>
    public static string Create(string hint, ISet<string> used)
    {
        ArgumentNullException.ThrowIfNull(hint);
        ArgumentNullException.ThrowIfNull(used);

        var sanitized = Sanitize(hint);
        if (used.Add(sanitized))
        {
            return sanitized;
        }

        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(hint)))[..8];
        var hashed = Truncate(sanitized, MaxLength - 9) + "_" + hash;
        if (used.Add(hashed))
        {
            return hashed;
        }

        for (var n = 2; ; n++)
        {
            var candidate = Truncate(sanitized, MaxLength - 9 - n.ToString().Length - 1) + "_" + hash + "_" + n;
            if (used.Add(candidate))
            {
                return candidate;
            }
        }
    }

    private static string Sanitize(string hint)
    {
        var sb = new StringBuilder(hint.Length + 1);
        foreach (var c in hint)
        {
            sb.Append(IsPart(c) ? c : '_');
        }

        if (sb.Length == 0 || !IsStart(sb[0]))
        {
            sb.Insert(0, '_');
        }

        return Truncate(sb.ToString(), MaxLength);
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max];

    private static bool IsStart(char c) => c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or '_';

    private static bool IsPart(char c) => IsStart(c) || c is (>= '0' and <= '9') or '.';
}
