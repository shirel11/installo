namespace Installo.Core.Model;

/// <summary>Target processor architecture of the package.</summary>
public enum Platform
{
    /// <summary>32-bit x86.</summary>
    X86,
    /// <summary>64-bit x64.</summary>
    X64,
    /// <summary>64-bit ARM.</summary>
    Arm64,
}

/// <summary>Who the product is installed for.</summary>
public enum InstallScope
{
    /// <summary>All users, needs administrator rights.</summary>
    PerMachine,
    /// <summary>Current user only, no elevation.</summary>
    PerUser,
    /// <summary>The user chooses at install time.</summary>
    Dual,
}

/// <summary>Where a shortcut is created.</summary>
public enum ShortcutLocation
{
    /// <summary>Start menu programs folder.</summary>
    StartMenu,
    /// <summary>Desktop.</summary>
    Desktop,
    /// <summary>Startup folder.</summary>
    Startup,
}

/// <summary>Registry hive.</summary>
public enum RegistryRoot
{
    /// <summary>HKEY_LOCAL_MACHINE.</summary>
    Hklm,
    /// <summary>HKEY_CURRENT_USER.</summary>
    Hkcu,
    /// <summary>HKEY_CLASSES_ROOT.</summary>
    Hkcr,
    /// <summary>HKEY_USERS.</summary>
    Hku,
    /// <summary>HKLM for per-machine installs, HKCU for per-user installs.</summary>
    Hkmu,
}

/// <summary>Registry value type.</summary>
public enum RegistryValueType
{
    /// <summary>REG_SZ.</summary>
    String,
    /// <summary>REG_EXPAND_SZ.</summary>
    ExpandString,
    /// <summary>REG_DWORD.</summary>
    Dword,
    /// <summary>REG_QWORD.</summary>
    Qword,
    /// <summary>REG_MULTI_SZ; items are separated by a newline in <see cref="RegistrySpec.Value"/>.</summary>
    MultiString,
    /// <summary>REG_BINARY; the value is a hex string.</summary>
    Binary,
}

/// <summary>How an environment variable is changed.</summary>
public enum EnvironmentAction
{
    /// <summary>Set (replace) the value.</summary>
    Set,
    /// <summary>Append to an existing value.</summary>
    Append,
    /// <summary>Prepend to an existing value.</summary>
    Prepend,
}

/// <summary>What Windows does after a service failure (YAML <c>services[].recovery</c>).</summary>
public enum ServiceFailureAction
{
    /// <summary>Nothing.</summary>
    None,
    /// <summary>Restart the service.</summary>
    Restart,
    /// <summary>Restart the computer.</summary>
    Reboot,
    /// <summary>Run a command.</summary>
    Run,
}

/// <summary>Windows service start type.</summary>
public enum ServiceStart
{
    /// <summary>Starts at boot.</summary>
    Auto,
    /// <summary>Starts at boot, after other automatic services.</summary>
    DelayedAuto,
    /// <summary>Starts on demand.</summary>
    Manual,
    /// <summary>Cannot be started.</summary>
    Disabled,
}

/// <summary>Which files a major upgrade replaces.</summary>
public enum UpgradeReplace
{
    /// <summary>The old product is removed first, then every file of the new version is installed (the default).</summary>
    All,
    /// <summary>The new version is installed over the old one and the old product is removed afterwards, so Windows Installer replaces only the files that differ.</summary>
    Changed,
}
