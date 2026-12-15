using System.Text.RegularExpressions;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Import;

/// <summary>
/// Maps a launch condition of a WiX source or an MSI to <c>requirements.custom</c> when it is simple: it uses only standard Windows
/// Installer properties (<c>VersionNT</c>, <c>PhysicalMemory</c>, ...) or properties the import carries over. A condition that reads a
/// property set by a search or a custom action is not mapped, because the property would be empty and the install would always stop.
/// </summary>
internal static partial class LaunchConditionMapper
{
    private static readonly HashSet<string> Operators = new(StringComparer.OrdinalIgnoreCase) { "NOT", "AND", "OR", "XOR", "EQV", "IMP" };

    private static readonly HashSet<string> StandardProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "Installed", "VersionNT", "VersionNT64", "WindowsBuild", "ServicePackLevel", "ServicePackLevelMinor", "MsiNTProductType", "PhysicalMemory",
        "Privileged", "AdminUser", "VersionMsi", "VersionDatabase", "Intel", "MsiAMD64", "Msix64", "ComputerName", "SystemLanguageID",
        "RemoteAdminTS", "TerminalServer", "ScreenX", "ScreenY", "ColorBits", "Version9X", "VersionNT64", "REMOVE", "REINSTALL", "UPGRADINGPRODUCTCODE",
    };

    [GeneratedRegex(@"""[^""]*""")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"[%&!$]?[A-Za-z_][A-Za-z0-9_.]*")]
    private static partial Regex Identifier();

    /// <summary>True (with the requirement) when the condition is simple. <paramref name="knownProperties"/> are the properties the import keeps.</summary>
    public static bool TryMap(string? condition, string? message, IReadOnlySet<string> knownProperties, out CustomRequirement? requirement)
    {
        requirement = null;
        var text = Regex.Replace(condition ?? "", @"\s+", " ").Trim();
        const string installedOr = "Installed OR ";
        if (text.StartsWith(installedOr, StringComparison.OrdinalIgnoreCase))
        {
            text = text[installedOr.Length..].Trim(); // the build adds 'Installed OR (...)' itself
        }

        if (text.Length == 0 || text.Contains("$(", StringComparison.Ordinal) || !ProjectParser.IsWellFormedCondition(text, out _))
        {
            return false;
        }

        foreach (Match m in Identifier().Matches(Quoted().Replace(text, "\"\"")))
        {
            var name = m.Value;
            if (name[0] == '$' || name[0] == '&' || name[0] == '!' || name[0] == '%')
            {
                return false; // component, feature and environment references are not simple
            }

            if (!Operators.Contains(name) && !StandardProperties.Contains(name) && !knownProperties.Contains(name))
            {
                return false;
            }
        }

        var cleaned = message is { Length: > 0 } && !message.Contains("!(", StringComparison.Ordinal) && !message.Contains("$(", StringComparison.Ordinal)
            ? Regex.Replace(message, @"\s+", " ").Trim()
            : null;
        requirement = new CustomRequirement(text, cleaned);
        return true;
    }
}
