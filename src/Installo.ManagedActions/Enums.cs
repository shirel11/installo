namespace Installo.ManagedActions;

/// <summary>What a custom action method returns. The values are the Windows Installer return codes.</summary>
public enum ActionResult
{
    /// <summary>The action succeeded (ERROR_SUCCESS).</summary>
    Success = 0,

    /// <summary>Skip the rest of the sequence; the install ends successfully (ERROR_NO_MORE_ITEMS).</summary>
    SkipRemainingActions = 259,

    /// <summary>The user cancelled (ERROR_INSTALL_USEREXIT).</summary>
    UserExit = 1602,

    /// <summary>The action failed and the install rolls back (ERROR_INSTALL_FAILURE).</summary>
    Failure = 1603,

    /// <summary>The action did not run (ERROR_FUNCTION_NOT_CALLED).</summary>
    NotExecuted = 1626,
}

/// <summary>Kind of message passed to <see cref="Session.Message"/> (INSTALLMESSAGE). Combine with button and icon flags (MB_*) when needed.</summary>
public enum InstallMessage
{
    /// <summary>Premature termination.</summary>
    FatalExit = 0x00000000,

    /// <summary>An error message, shown to the user.</summary>
    Error = 0x01000000,

    /// <summary>A warning message, shown to the user.</summary>
    Warning = 0x02000000,

    /// <summary>A user request message, shown to the user.</summary>
    User = 0x03000000,

    /// <summary>An informative message for the log only.</summary>
    Info = 0x04000000,

    /// <summary>Start of an action: field 1 action name, 2 description, 3 template for action data.</summary>
    ActionStart = 0x08000000,

    /// <summary>Data for the current action (filled into the ActionStart template).</summary>
    ActionData = 0x09000000,

    /// <summary>Progress bar information.</summary>
    Progress = 0x0A000000,

    /// <summary>Common data for the dialog (language, caption).</summary>
    CommonData = 0x0B000000,
}

/// <summary>The answer to <see cref="Session.Message"/> (IDOK and friends).</summary>
public enum MessageResult
{
    /// <summary>No action was taken.</summary>
    None = 0,

    /// <summary>OK.</summary>
    OK = 1,

    /// <summary>Cancel: the user wants to stop the install. Return <see cref="ActionResult.UserExit"/>.</summary>
    Cancel = 2,

    /// <summary>Abort.</summary>
    Abort = 3,

    /// <summary>Retry.</summary>
    Retry = 4,

    /// <summary>Ignore.</summary>
    Ignore = 5,

    /// <summary>Yes.</summary>
    Yes = 6,

    /// <summary>No.</summary>
    No = 7,
}

/// <summary>Run modes for <see cref="Session.GetMode"/> and <see cref="Session.SetMode"/> (MSIRUNMODE).</summary>
public enum InstallRunMode
{
    /// <summary>Administrative mode install.</summary>
    Admin = 0,

    /// <summary>Advertisement.</summary>
    Advertise = 1,

    /// <summary>Maintenance mode (the product is installed).</summary>
    Maintenance = 2,

    /// <summary>Rollback is enabled.</summary>
    RollbackEnabled = 3,

    /// <summary>Logging is active.</summary>
    LogEnabled = 4,

    /// <summary>Executing or spooling operations.</summary>
    Operations = 5,

    /// <summary>A reboot is needed after the install (settable).</summary>
    RebootAtEnd = 6,

    /// <summary>A reboot is needed to continue the install (settable).</summary>
    RebootNow = 7,

    /// <summary>Installing files from cabinets.</summary>
    Cabinet = 8,

    /// <summary>The action runs in the install script (deferred).</summary>
    Scheduled = 16,

    /// <summary>The action runs as a rollback action.</summary>
    Rollback = 17,

    /// <summary>The action runs as a commit action.</summary>
    Commit = 18,
}

/// <summary>Install state of a feature or component (INSTALLSTATE).</summary>
public enum InstallState
{
    /// <summary>No action, or unknown.</summary>
    Unknown = -1,

    /// <summary>Broken.</summary>
    Broken = 0,

    /// <summary>Advertised.</summary>
    Advertised = 1,

    /// <summary>Not installed, or to be removed.</summary>
    Absent = 2,

    /// <summary>Installed locally.</summary>
    Local = 3,

    /// <summary>Run from source.</summary>
    Source = 4,

    /// <summary>The default state.</summary>
    Default = 5,
}
