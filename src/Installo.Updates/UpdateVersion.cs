using System.Globalization;

namespace Installo.Updates;

/// <summary>Version numbers of the form <c>major.minor[.build[.revision]]</c> (digits only), compared numerically.</summary>
public static class UpdateVersion
{
    /// <summary>Parses a version. Rejects text, pre-release suffixes and numbers above 65535 (the MSI limit for the first three parts).</summary>
    /// <param name="text">For example <c>1.4.0</c>.</param>
    /// <param name="version">The version with missing parts set to 0.</param>
    /// <returns>True when the text is valid.</returns>
    public static bool TryParse(string? text, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Trim().Split('.');
        if (parts.Length is < 2 or > 4)
        {
            return false;
        }

        var numbers = new int[4];
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length is 0 or > 9 || !parts[i].All(char.IsAsciiDigit)
                || !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]) || numbers[i] > 65535)
            {
                return false;
            }
        }

        version = new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
        return true;
    }

    /// <summary>Parses a version or throws.</summary>
    /// <param name="text">The text.</param>
    /// <param name="what">Name of the field, for the message.</param>
    /// <exception cref="UpdateException">The text is not a valid version.</exception>
    public static Version Parse(string? text, string what) =>
        TryParse(text, out var version)
            ? version
            : throw new UpdateException(UpdateError.FeedInvalid, $"'{what}' must be a version such as 1.4.0 (digits and dots, up to four parts), not '{text}'.");
}
