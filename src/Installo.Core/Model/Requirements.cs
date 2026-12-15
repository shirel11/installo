using System.Globalization;
using System.Text.RegularExpressions;

namespace Installo.Core.Model;

/// <summary>
/// Conditions the target computer must meet before the install starts (YAML <c>requirements:</c>). Each one becomes a launch
/// condition (with a message in the product language) and, for <see cref="Installed"/>, a search.
/// </summary>
public sealed record RequirementsSpec
{
    /// <summary>Minimum Windows: <c>10.0.17763</c>, <c>6.1</c> or an alias (<c>10</c>, <c>11</c>, <c>server2019</c>). Null for no check.</summary>
    public WindowsRequirement? Windows { get; init; }

    /// <summary>Required processor architecture of Windows. Null: only what <c>platform</c> already implies.</summary>
    public Platform? Architecture { get; init; }

    /// <summary>The installer must run elevated (Windows property <c>Privileged</c>).</summary>
    public bool Admin { get; init; }

    /// <summary>Minimum physical memory in MB (property <c>PhysicalMemory</c>). Null for no check.</summary>
    public int? MemoryMb { get; init; }

    /// <summary>Other products or runtimes that must (or must not) be present.</summary>
    public IReadOnlyList<InstalledRequirement> Installed { get; init; } = [];

    /// <summary>Raw MSI conditions (advanced).</summary>
    public IReadOnlyList<CustomRequirement> Custom { get; init; } = [];

    /// <summary>True when nothing is required.</summary>
    public bool IsEmpty => Windows is null && Architecture is null && !Admin && MemoryMb is null && Installed.Count == 0 && Custom.Count == 0;
}

/// <summary>How an <see cref="InstalledRequirement"/> is found.</summary>
public enum RequirementSource
{
    /// <summary>A registry key or value (<c>HKLM\Software\Contoso\Runtime@Version</c>).</summary>
    Registry,
    /// <summary>A file (<c>[ProgramFilesFolder]Contoso\tool.exe</c>); <c>minVersion</c> compares the file version.</summary>
    File,
    /// <summary>An installed product, found by its upgrade code.</summary>
    Product,
}

/// <summary>A product, runtime or file that must be present (or absent) on the computer.</summary>
/// <param name="Name">Friendly name used in the default message.</param>
/// <param name="Source">How it is found.</param>
/// <param name="Location">Registry path (with optional <c>@value</c>), file path or upgrade code GUID, depending on <paramref name="Source"/>.</param>
/// <param name="MinVersion">Minimum version, or null for any.</param>
/// <param name="Message">Message shown when the requirement fails. Null for a generated one.</param>
/// <param name="Present">True (default): it must exist. False: it must not exist.</param>
public sealed record InstalledRequirement(string Name, RequirementSource Source, string Location, string? MinVersion = null, string? Message = null, bool Present = true);

/// <summary>A raw MSI condition that must be true.</summary>
/// <param name="Condition">MSI condition text.</param>
/// <param name="Message">Message shown when it is false. Null for a generic one.</param>
public sealed record CustomRequirement(string Condition, string? Message = null);

/// <summary>A minimum Windows version.</summary>
/// <param name="Text">The text written in the YAML file.</param>
/// <param name="Major">Major version (6 or 10).</param>
/// <param name="Minor">Minor version.</param>
/// <param name="Build">Minimum build number, or null.</param>
/// <param name="Display">Friendly name for messages (<c>Windows 11</c>), or null for a numeric version.</param>
public sealed record WindowsRequirement(string Text, int Major, int Minor, int? Build, string? Display)
{
    private static readonly Regex Numeric = new(@"^(?<a>\d{1,2})\.(?<b>\d{1,2})(\.(?<c>\d{1,6}))?$", RegexOptions.CultureInvariant);

    // alias -> (major, minor, build, display)
    private static readonly Dictionary<string, (int Major, int Minor, int? Build, string Display)> Aliases = new(StringComparer.Ordinal)
    {
        ["7"] = (6, 1, null, "Windows 7"),
        ["8"] = (6, 2, null, "Windows 8"),
        ["8.1"] = (6, 3, null, "Windows 8.1"),
        ["10"] = (10, 0, null, "Windows 10"),
        ["11"] = (10, 0, 22000, "Windows 11"),
        ["server2008r2"] = (6, 1, null, "Windows Server 2008 R2"),
        ["server2012"] = (6, 2, null, "Windows Server 2012"),
        ["server2012r2"] = (6, 3, null, "Windows Server 2012 R2"),
        ["server2016"] = (10, 0, 14393, "Windows Server 2016"),
        ["server2019"] = (10, 0, 17763, "Windows Server 2019"),
        ["server2022"] = (10, 0, 20348, "Windows Server 2022"),
        ["server2025"] = (10, 0, 26100, "Windows Server 2025"),
    };

    /// <summary>Accepted aliases, for diagnostics.</summary>
    public static IReadOnlyCollection<string> AliasNames => Aliases.Keys;

    /// <summary>Parses <c>10.0.17763</c>, <c>6.1</c>, <c>10</c>, <c>11</c> or <c>server2019</c> (case and spaces are ignored; a leading "windows" is allowed).</summary>
    public static bool TryParse(string text, out WindowsRequirement? result)
    {
        result = null;
        var key = text.Trim().Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal).ToLowerInvariant();
        if (key.StartsWith("windows", StringComparison.Ordinal))
        {
            key = key["windows".Length..];
        }

        if (Aliases.TryGetValue(key, out var alias))
        {
            result = new WindowsRequirement(text, alias.Major, alias.Minor, alias.Build, alias.Display);
            return true;
        }

        var m = Numeric.Match(key);
        if (!m.Success)
        {
            return false;
        }

        var major = int.Parse(m.Groups["a"].Value, CultureInfo.InvariantCulture);
        var minor = int.Parse(m.Groups["b"].Value, CultureInfo.InvariantCulture);
        int? build = m.Groups["c"].Success ? int.Parse(m.Groups["c"].Value, CultureInfo.InvariantCulture) : null;
        if (major < 5)
        {
            return false;
        }

        result = new WindowsRequirement(text, major, minor, build, null);
        return true;
    }

    /// <summary>Windows Installer <c>VersionNT</c> value: major * 100 + minor.</summary>
    public int VersionNT => Major * 100 + Minor;

    /// <summary>The version as text, for messages: <c>10.0.17763</c>.</summary>
    public string VersionText => Build is { } b ? $"{Major}.{Minor}.{b}" : $"{Major}.{Minor}";
}
