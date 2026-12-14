using System.Globalization;

namespace Installo.Core.Ids;

/// <summary>A Windows Installer product version: major.minor.build[.revision].</summary>
/// <remarks>Limits: major and minor up to 255, build and revision up to 65535. Upgrades ignore the revision.</remarks>
public readonly record struct MsiVersion(int Major, int Minor, int Build, int? Revision = null) : IComparable<MsiVersion>
{
    /// <summary>Parses a version or throws <see cref="FormatException"/> with an explanation.</summary>
    public static MsiVersion Parse(string text) =>
        TryParse(text, out var version, out var error) ? version : throw new FormatException(error);

    /// <summary>Parses a version. On failure <paramref name="error"/> explains what is wrong.</summary>
    public static bool TryParse(string? text, out MsiVersion version, out string? error)
    {
        version = default;
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "Version is empty. Use the form major.minor.build, for example 1.2.0.";
            return false;
        }

        var parts = text.Trim().Split('.');
        if (parts.Length is < 3 or > 4)
        {
            error = $"Version '{text}' must have 3 or 4 numeric fields (major.minor.build[.revision]), for example 1.2.0.";
            return false;
        }

        string[] names = ["major", "minor", "build", "revision"];
        int[] max = [255, 255, 65535, 65535];
        var values = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out values[i]))
            {
                error = $"Version '{text}': the {names[i]} field '{parts[i]}' is not a non-negative whole number.";
                return false;
            }

            if (values[i] > max[i])
            {
                error = $"Version '{text}': the {names[i]} field {values[i]} exceeds the MSI limit of {max[i]}.";
                return false;
            }
        }

        version = new MsiVersion(values[0], values[1], values[2], parts.Length == 4 ? values[3] : null);
        return true;
    }

    /// <summary>Full comparison including the revision (a missing revision counts as 0).</summary>
    public int CompareTo(MsiVersion other)
    {
        var c = CompareForUpgrade(other);
        return c != 0 ? c : (Revision ?? 0).CompareTo(other.Revision ?? 0);
    }

    /// <summary>Comparison the way Windows Installer upgrades see it: the revision field is ignored.</summary>
    public int CompareForUpgrade(MsiVersion other)
    {
        var c = Major.CompareTo(other.Major);
        if (c != 0)
        {
            return c;
        }

        c = Minor.CompareTo(other.Minor);
        return c != 0 ? c : Build.CompareTo(other.Build);
    }

    /// <summary>A warning text when the revision is non-zero (upgrades ignore it), otherwise null.</summary>
    public string? RevisionWarning =>
        Revision is > 0
            ? $"The 4th version field ({Revision}) in '{this}' is ignored by Windows Installer upgrades. Two versions that differ only in it are treated as the same version; increase the build field instead."
            : null;

    /// <summary>The version as MSI stores it, for example 1.2.3 or 1.2.3.4.</summary>
    public override string ToString() => Revision is null ? $"{Major}.{Minor}.{Build}" : $"{Major}.{Minor}.{Build}.{Revision}";
}
