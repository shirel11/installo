using System.Text.RegularExpressions;

namespace Installo.Core.Parsing;

/// <summary>
/// The rule for the name of a custom page field, which is a public MSI property (<c>pages[].fields[].id</c>, a <c>field</c> block id).
/// The parser checks the syntax (INS1052, at most 72 characters); the build adds the length limit of 40, the reserved names and the
/// <c>INSTALLO_</c> prefix. <see cref="Pattern"/> is the whole rule in one expression, for editors.
/// </summary>
public static partial class PropertyNameRules
{
    /// <summary>Most characters of a field id the build accepts.</summary>
    public const int MaxLength = 40;

    /// <summary>
    /// The complete rule as a regular expression (ECMAScript and .NET compatible): upper case letters, digits and underscore, starting
    /// with a letter or an underscore, at most 40 characters, and not starting with <c>INSTALLO_</c> (reserved for Installo).
    /// </summary>
    public const string Pattern = "^(?!INSTALLO_)[A-Z_][A-Z0-9_]{0,39}$";

    /// <summary>Property names that Windows Installer or Installo owns; a field cannot use them.</summary>
    public static IReadOnlySet<string> Reserved { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "INSTALLDIR", "TARGETDIR", "ALLUSERS", "REINSTALL", "REINSTALLMODE", "REMOVE", "ADDLOCAL", "ADDSOURCE", "ADVERTISE",
        "ARPNOMODIFY", "ARPNOREMOVE", "ARPNOREPAIR", "ARPSYSTEMCOMPONENT", "SecureCustomProperties", "MsiHiddenProperties",
    };

    [GeneratedRegex(Pattern, RegexOptions.CultureInvariant)]
    private static partial Regex Rule();

    /// <summary>True when <paramref name="name"/> follows <see cref="Pattern"/> and is not in <see cref="Reserved"/>.</summary>
    public static bool IsValid(string name) => Rule().IsMatch(name) && !Reserved.Contains(name);
}
