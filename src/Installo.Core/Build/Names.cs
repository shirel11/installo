using System.Text;

namespace Installo.Core.Build;

/// <summary>Helpers for file and folder names that go into MSI tables.</summary>
internal static class Names
{
    private static readonly char[] InvalidNameChars = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    /// <summary>True when the text can be one file or folder name segment.</summary>
    public static bool IsValidSegment(string segment) =>
        segment.Length is > 0 and <= 255
        && segment is not ("." or "..")
        && segment.IndexOfAny(InvalidNameChars) < 0
        && !segment.Any(char.IsControl)
        && !segment.Contains('[')
        && !segment.Contains(']');

    /// <summary>Removes characters that are not allowed in file names; never returns an empty text.</summary>
    public static string SafeFileName(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (Array.IndexOf(InvalidNameChars, c) < 0 && !char.IsControl(c))
            {
                sb.Append(c);
            }
        }

        var result = sb.ToString().Trim().TrimEnd('.');
        return result.Length == 0 ? "Product" : result;
    }

    /// <summary>Escapes <c>[</c> and <c>]</c> so literal text is not read as a property reference in formatted columns.</summary>
    public static string EscapeFormatted(string text) =>
        text.Replace("[", "[\\[]", StringComparison.Ordinal).Replace("]", "[\\]]", StringComparison.Ordinal);

    /// <summary>Normalizes a relative install path: backslashes, no leading or trailing separators.</summary>
    public static string NormalizeRelative(string path) =>
        string.Join('\\', path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries));
}
