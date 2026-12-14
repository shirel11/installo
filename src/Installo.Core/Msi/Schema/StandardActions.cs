namespace Installo.Core.Msi.Schema;

/// <summary>A standard action with its recommended sequence number and optional condition.</summary>
/// <param name="Name">Action name as it appears in the sequence table.</param>
/// <param name="Sequence">Recommended sequence number.</param>
/// <param name="Condition">Recommended condition, or <see langword="null"/> for none.</param>
public sealed record StandardAction(string Name, int Sequence, string? Condition = null);

/// <summary>
/// Standard actions and the sequence numbers Microsoft suggests for each sequence table
/// ("Suggested InstallExecuteSequence" and the related pages). Lists are ordered by sequence.
/// </summary>
public static class StandardActions
{
    /// <summary>Suggested <c>InstallExecuteSequence</c> contents.</summary>
    public static IReadOnlyList<StandardAction> InstallExecuteSequence { get; } = new StandardAction[]
    {
        new("LaunchConditions", 100),
        new("AppSearch", 400),
        new("CCPSearch", 500, "NOT Installed"),
        new("RMCCPSearch", 600, "NOT Installed"),
        new("ValidateProductID", 700),
        new("CostInitialize", 800),
        new("FileCost", 900),
        new("CostFinalize", 1000),
        new("SetODBCFolders", 1100),
        new("InstallValidate", 1400),
        new("InstallInitialize", 1500),
        new("AllocateRegistrySpace", 1550, "NOT Installed"),
        new("ProcessComponents", 1600),
        new("UnpublishComponents", 1700),
        new("UnpublishFeatures", 1800),
        new("StopServices", 1900, "VersionNT"),
        new("DeleteServices", 2000, "VersionNT"),
        new("UnregisterComPlus", 2100),
        new("SelfUnregModules", 2200),
        new("UnregisterTypeLibraries", 2300),
        new("RemoveODBC", 2400),
        new("UnregisterFonts", 2500),
        new("RemoveRegistryValues", 2600),
        new("UnregisterClassInfo", 2700),
        new("UnregisterExtensionInfo", 2800),
        new("UnregisterProgIdInfo", 2900),
        new("UnregisterMIMEInfo", 3000),
        new("RemoveIniValues", 3100),
        new("RemoveShortcuts", 3200),
        new("RemoveEnvironmentStrings", 3300),
        new("RemoveDuplicateFiles", 3400),
        new("RemoveFiles", 3500),
        new("RemoveFolders", 3600),
        new("CreateFolders", 3700),
        new("MoveFiles", 3800),
        new("InstallFiles", 4000),
        new("PatchFiles", 4090),
        new("DuplicateFiles", 4210),
        new("BindImage", 4300),
        new("CreateShortcuts", 4500),
        new("RegisterClassInfo", 4600),
        new("RegisterExtensionInfo", 4700),
        new("RegisterProgIdInfo", 4800),
        new("RegisterMIMEInfo", 4900),
        new("WriteRegistryValues", 5000),
        new("WriteIniValues", 5100),
        new("WriteEnvironmentStrings", 5200),
        new("RegisterFonts", 5300),
        new("InstallODBC", 5400),
        new("RegisterTypeLibraries", 5500),
        new("SelfRegModules", 5600),
        new("RegisterComPlus", 5700),
        new("InstallServices", 5800, "VersionNT"),
        new("StartServices", 5900, "VersionNT"),
        new("RegisterUser", 6000),
        new("RegisterProduct", 6100),
        new("PublishComponents", 6200),
        new("PublishFeatures", 6300),
        new("PublishProduct", 6400),
        new("InstallFinalize", 6600),
    };

    /// <summary>Suggested <c>InstallUISequence</c> contents.</summary>
    public static IReadOnlyList<StandardAction> InstallUISequence { get; } = new StandardAction[]
    {
        new("FatalErrorDlg", -3),
        new("UserExitDlg", -2),
        new("ExitDlg", -1),
        new("LaunchConditions", 100),
        new("PrepareDlg", 140),
        new("AppSearch", 400),
        new("CCPSearch", 500, "NOT Installed"),
        new("RMCCPSearch", 600, "NOT Installed"),
        new("CostInitialize", 800),
        new("FileCost", 900),
        new("CostFinalize", 1000),
        new("WelcomeDlg", 1230, "NOT Installed"),
        new("ResumeDlg", 1240, "Installed AND ( RESUME OR Preselected)"),
        new("MaintenanceWelcomeDlg", 1250, "Installed AND NOT RESUME AND NOT Preselected"),
        new("ProgressDlg", 1280),
        new("ExecuteAction", 1300),
    };

    /// <summary>Suggested <c>AdminExecuteSequence</c> contents.</summary>
    public static IReadOnlyList<StandardAction> AdminExecuteSequence { get; } = new StandardAction[]
    {
        new("CostInitialize", 800),
        new("FileCost", 900),
        new("CostFinalize", 1000),
        new("InstallValidate", 1400),
        new("InstallInitialize", 1500),
        new("InstallAdminPackage", 3900),
        new("InstallFiles", 4000),
        new("InstallFinalize", 6600),
    };

    /// <summary>Suggested <c>AdminUISequence</c> contents.</summary>
    public static IReadOnlyList<StandardAction> AdminUISequence { get; } = new StandardAction[]
    {
        new("FatalErrorDlg", -3),
        new("UserExitDlg", -2),
        new("ExitDlg", -1),
        new("PrepareDlg", 140),
        new("CostInitialize", 800),
        new("FileCost", 900),
        new("CostFinalize", 1000),
        new("AdminWelcomeDlg", 1230),
        new("ProgressDlg", 1280),
        new("ExecuteAction", 1300),
    };

    /// <summary>Suggested <c>AdvtExecuteSequence</c> contents.</summary>
    public static IReadOnlyList<StandardAction> AdvtExecuteSequence { get; } = new StandardAction[]
    {
        new("CostInitialize", 800),
        new("CostFinalize", 1000),
        new("InstallValidate", 1400),
        new("InstallInitialize", 1500),
        new("CreateShortcuts", 4500),
        new("RegisterClassInfo", 4600),
        new("RegisterExtensionInfo", 4700),
        new("RegisterProgIdInfo", 4800),
        new("RegisterMIMEInfo", 4900),
        new("PublishComponents", 6200),
        new("PublishFeatures", 6300),
        new("PublishProduct", 6400),
        new("InstallFinalize", 6600),
    };

    /// <summary>Gets the suggested actions for a sequence table by its table name, or null if unknown.</summary>
    public static IReadOnlyList<StandardAction>? ForTable(string tableName) => tableName switch
    {
        "InstallExecuteSequence" => InstallExecuteSequence,
        "InstallUISequence" => InstallUISequence,
        "AdminExecuteSequence" => AdminExecuteSequence,
        "AdminUISequence" => AdminUISequence,
        "AdvtExecuteSequence" => AdvtExecuteSequence,
        _ => null,
    };
}
