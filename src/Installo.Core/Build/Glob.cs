using System.Text;
using System.Text.RegularExpressions;

namespace Installo.Core.Build;

/// <summary>
/// Small glob matcher for forward-slash relative paths. <c>*</c> and <c>?</c> stay inside one path segment,
/// <c>**</c> crosses segments. Matching ignores case.
/// </summary>
internal sealed class Glob
{
    private readonly Regex _regex;
    private readonly bool _anySegment;

    private Glob(Regex regex, bool anySegment)
    {
        _regex = regex;
        _anySegment = anySegment;
    }

    /// <summary>A pattern that must match the whole relative path (used to select files).</summary>
    public static Glob Include(string pattern) =>
        new(new Regex("^" + Translate(Normalize(pattern)) + "$", Options), false);

    /// <summary>
    /// An exclusion pattern. Without a slash it matches any single path segment (so <c>*.pdb</c> and <c>obj</c> work at any depth);
    /// with a slash it matches the path from its start, including everything below a matched folder.
    /// </summary>
    public static Glob Exclude(string pattern)
    {
        var normalized = Normalize(pattern);
        return normalized.Contains('/')
            ? new Glob(new Regex("^" + Translate(normalized) + "(?:/.*)?$", Options), false)
            : new Glob(new Regex("^" + Translate(normalized) + "$", Options), true);
    }

    /// <summary>True when the forward-slash relative path matches.</summary>
    public bool IsMatch(string relativePath)
    {
        if (!_anySegment)
        {
            return _regex.IsMatch(relativePath);
        }

        foreach (var segment in relativePath.Split('/'))
        {
            if (_regex.IsMatch(segment))
            {
                return true;
            }
        }

        return false;
    }

    private static RegexOptions Options => RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline;

    private static string Normalize(string pattern)
    {
        var p = pattern.Replace('\\', '/');
        while (p.StartsWith("./", StringComparison.Ordinal))
        {
            p = p[2..];
        }

        return p.TrimStart('/');
    }

    private static string Translate(string pattern)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            if (c == '*' && i + 1 < pattern.Length && pattern[i + 1] == '*')
            {
                if (i + 2 < pattern.Length && pattern[i + 2] == '/')
                {
                    sb.Append("(?:.*/)?");
                    i += 2;
                }
                else
                {
                    sb.Append(".*");
                    i++;
                }
            }
            else if (c == '*')
            {
                sb.Append("[^/]*");
            }
            else if (c == '?')
            {
                sb.Append("[^/]");
            }
            else
            {
                sb.Append(Regex.Escape(c.ToString()));
            }
        }

        return sb.ToString();
    }
}
