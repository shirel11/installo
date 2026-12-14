using System.Text.RegularExpressions;

namespace Installo.Core.Ids;

/// <summary>Rules for MSI public property names (upper case) that are passed on the msiexec command line.</summary>
public static partial class MsiPropertyName
{
    /// <summary>True when the name is a valid public property: upper case letter or underscore first, then upper case letters, digits, '_' or '.', at most 72 characters.</summary>
    public static bool IsValidPublic(string? name) => name is not null && PublicPattern().IsMatch(name);

    /// <summary>Message that explains the rule, for a rejected <paramref name="name"/>.</summary>
    public static string Describe(string name) =>
        $"'{name}' is not a valid public property name. Use upper case letters, digits, '_' and '.', starting with a letter or '_' (at most 72 characters).";

    [GeneratedRegex(@"^[A-Z_][A-Z0-9_.]{0,71}\z", RegexOptions.CultureInvariant)]
    private static partial Regex PublicPattern();
}
