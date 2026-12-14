namespace Installo.Core.Build;

/// <summary>Diagnostic codes of the <c>instrumentation</c> section: INS1150-INS1159 (YAML), INS3180-INS3189 (builder), INS4180-INS4189 (lint).</summary>
public static class InstrumentationCodes
{
    /// <summary>A <c>manifest</c> or <c>resourceFile</c> path is blank, absolute, contains '..' or characters Windows does not allow.</summary>
    public const string InvalidPath = "INS1150";

    /// <summary>A <c>manifest</c> is not a <c>.man</c> or <c>.xml</c> file, or a <c>resourceFile</c> is not a <c>.dll</c> or <c>.exe</c> file.</summary>
    public const string UnsupportedType = "INS1151";

    /// <summary>The same manifest is listed twice in <c>etwManifests</c> or in <c>perfCounters</c>.</summary>
    public const string DuplicateManifest = "INS1152";

    /// <summary>A manifest is not installed by the package (the <c>manifest</c> file is not among the installed files).</summary>
    public const string ManifestNotInstalled = "INS3180";

    /// <summary>The <c>resourceFile</c> of an ETW manifest is not among the installed files.</summary>
    public const string ResourceNotInstalled = "INS3181";

    /// <summary>A command line is longer than the 255 characters the CustomAction table allows, or a condition is longer than the sequence table allows.</summary>
    public const string TooLong = "INS3182";

    /// <summary>More manifests than the reserved sequence ranges hold.</summary>
    public const string TooMany = "INS3183";

    /// <summary>An ETW manifest without <c>resourceFile</c> uses the resource and message file paths written in the manifest (information).</summary>
    public const string ManifestPaths = "INS4180";

    /// <summary>Performance counters are registered machine-wide with <c>lodctr.exe</c> and read from the install folder (information).</summary>
    public const string PerfCountersMachineWide = "INS4181";

    /// <summary>Instrumentation is registered by LocalSystem commands, which need administrator rights, but the package is per-user.</summary>
    public const string NeedsAdministrator = "INS4182";
}
