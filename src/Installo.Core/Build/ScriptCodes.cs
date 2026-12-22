namespace Installo.Core.Build;

/// <summary>Diagnostic codes of the <c>scripts</c> section: INS1120-INS1124 (YAML), INS3160-INS3162 (builder), INS4160-INS4162, INS4173 and INS4174 (lint).</summary>
public static class ScriptCodes
{
    /// <summary>A <c>run</c> path is blank, absolute, contains '..' or characters Windows does not allow.</summary>
    public const string InvalidRun = "INS1120";

    /// <summary>A <c>run</c> file is not a <c>.ps1</c>, <c>.exe</c>, <c>.cmd</c> or <c>.bat</c> file.</summary>
    public const string UnsupportedType = "INS1121";

    /// <summary>A <c>when</c> value is not <c>install</c>, <c>uninstall</c> or <c>repair</c>, or the list is empty or repeats a value.</summary>
    public const string InvalidWhen = "INS1122";

    /// <summary>A <c>condition</c> is not well formed.</summary>
    public const string InvalidCondition = "INS1123";

    /// <summary>The <c>arguments</c> contain a line break or another control character.</summary>
    public const string InvalidArguments = "INS1124";

    /// <summary>The <c>run</c> file is not among the installed files.</summary>
    public const string RunNotInstalled = "INS3160";

    /// <summary>The command line or the condition of a script is longer than the 255 characters the CustomAction and sequence tables allow.</summary>
    public const string TooLong = "INS3161";

    /// <summary>More scripts than the reserved sequence ranges hold.</summary>
    public const string TooMany = "INS3162";

    /// <summary>A script runs as LocalSystem (information).</summary>
    public const string RunsAsSystem = "INS4160";

    /// <summary>An install or repair script ignores its exit code, so a failure does not stop the install.</summary>
    public const string IgnoredExitCode = "INS4161";

    /// <summary>A script that runs as LocalSystem is used in a per-user package, which has no administrator rights.</summary>
    public const string SystemInPerUser = "INS4162";

    /// <summary>The arguments of a script that runs as LocalSystem, or the data of a .NET action, have a property reference inside braces, which are passed as written.</summary>
    public const string BracesAreLiteral = "INS4173";

    /// <summary>The same texts use a property of the current installer run that a repair or uninstall gets with the value of the first install.</summary>
    public const string RunPropertyIsFrozen = "INS4174";

    /// <summary>A script uses <c>when: upgrade</c> in a package with a fixed <c>productCode</c> (minor upgrade or patch mode), where no major upgrade ever happens.</summary>
    public const string UpgradeNeedsMajorUpgrade = "INS3076";
}
