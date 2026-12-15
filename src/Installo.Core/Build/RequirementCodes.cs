namespace Installo.Core.Build;

/// <summary>Diagnostic codes of the <c>requirements</c> section: INS1077-INS1079 and INS1084-INS1087 (YAML), INS3072-INS3074 (builder).</summary>
public static class RequirementCodes
{
    /// <summary><c>requirements.windows</c> is not a version (<c>10.0.17763</c>) or a known alias (<c>10</c>, <c>11</c>, <c>server2019</c>).</summary>
    public const string InvalidWindows = "INS1077";

    /// <summary><c>requirements.memoryMb</c> is not a whole number between 1 and 4194304.</summary>
    public const string InvalidMemory = "INS1078";

    /// <summary>An <c>installed</c> entry names none or more than one of <c>registry</c>, <c>file</c> and <c>product</c>.</summary>
    public const string InstalledSource = "INS1079";

    /// <summary>The <c>registry</c> path, the <c>file</c> path or the <c>product</c> upgrade code of an <c>installed</c> entry is malformed.</summary>
    public const string InvalidLocation = "INS1084";

    /// <summary>A <c>minVersion</c> is not a version (up to four numbers separated by dots).</summary>
    public const string InvalidMinVersion = "INS1085";

    /// <summary><c>requirements.admin</c> is true for a per-user package, which never runs elevated.</summary>
    public const string AdminNeedsPerMachine = "INS1086";

    /// <summary>A <c>custom</c> requirement has no <c>condition</c>, or the condition is not well formed.</summary>
    public const string InvalidCustomCondition = "INS1087";

    /// <summary>A requirement contradicts <c>platform</c>: a 64-bit package cannot require 32-bit Windows.</summary>
    public const string ArchitectureConflict = "INS3072";

    /// <summary>A requirement condition or message is longer than the 255 characters the LaunchCondition table allows.</summary>
    public const string TooLong = "INS3073";

    /// <summary>Two requirements produce the same launch condition (the LaunchCondition table needs unique conditions).</summary>
    public const string Duplicate = "INS3074";
}

/// <summary>Diagnostic codes of the <c>drivers</c> section: INS1088-INS1089 (YAML), INS3075, INS3077, INS3078 and INS3080 (builder).</summary>
public static class DriverCodes
{
    /// <summary>A driver <c>inf</c> is blank, absolute, contains '..' or is not a <c>.inf</c> file.</summary>
    public const string InvalidInf = "INS1088";

    /// <summary><c>drivers</c> is used in a package that is not per-machine: installing a driver needs administrator rights.</summary>
    public const string NeedsPerMachine = "INS1089";

    /// <summary>The <c>inf</c> file of a driver is not among the installed files.</summary>
    public const string InfNotInstalled = "INS3075";

    /// <summary>More drivers than the reserved sequence numbers hold (12).</summary>
    public const string TooMany = "INS3077";

    /// <summary>The installed path of a driver is too long for the 255 characters of the data passed to the driver action.</summary>
    public const string InfPathTooLong = "INS3080";

    /// <summary>Drivers are added with pnputil as LocalSystem and must be signed (information).</summary>
    public const string Notes = "INS3078";
}
