namespace Installo.Core.Build;

/// <summary>Diagnostic codes produced by the MSI builder (INS3xxx).</summary>
public static class BuildCodes
{
    /// <summary>A file set source (file, folder or glob base) does not exist.</summary>
    public const string MissingSource = "INS3001";
    /// <summary>A file set matched no files.</summary>
    public const string EmptyMatch = "INS3002";
    /// <summary>Two items resolve to the same target path or name.</summary>
    public const string DuplicateTarget = "INS3003";
    /// <summary>The install directory template is not usable.</summary>
    public const string InvalidInstallDir = "INS3004";
    /// <summary>A user property name is not a valid public property name, or collides with a reserved one.</summary>
    public const string InvalidProperty = "INS3005";
    /// <summary>A shortcut, service, icon or working directory refers to something that is not installed.</summary>
    public const string UnresolvedReference = "INS3006";
    /// <summary>The version could not be read from an assembly or executable.</summary>
    public const string VersionFromAssembly = "INS3007";
    /// <summary>A registry value does not fit its declared type.</summary>
    public const string InvalidRegistryValue = "INS3008";
    /// <summary>The registry value type cannot be written by Windows Installer (REG_QWORD).</summary>
    public const string UnsupportedRegistryType = "INS3009";
    /// <summary>An environment variable definition is not valid.</summary>
    public const string InvalidEnvironment = "INS3010";
    /// <summary>The cabinet could not be created.</summary>
    public const string CabinetFailed = "INS3011";
    /// <summary>The MSI database could not be written.</summary>
    public const string MsiWriteFailed = "INS3012";
    /// <summary>An icon file is missing or has an unsupported type.</summary>
    public const string InvalidIcon = "INS3013";
    /// <summary>A file is larger than Windows Installer supports (2 GB minus one).</summary>
    public const string FileTooLarge = "INS3014";
    /// <summary>Warning: text contains characters the database codepage cannot store.</summary>
    public const string CodepageLoss = "INS3015";
    /// <summary>Warning: a per-user package contains something that needs administrator rights.</summary>
    public const string NeedsAdmin = "INS3016";
    /// <summary>Warning: a service password is stored in clear text in the MSI.</summary>
    public const string ServicePasswordInClear = "INS3017";
    /// <summary>Info: the version read from a file has a 4th field, which upgrades ignore.</summary>
    public const string VersionTrimmed = "INS3018";
    /// <summary>A file set target folder is not valid.</summary>
    public const string InvalidTarget = "INS3019";
    /// <summary>The product identity (name, manufacturer, upgrade code, features) is not usable.</summary>
    public const string InvalidProduct = "INS3020";
    /// <summary>Warning: a value was longer than the MSI column allows and was shortened.</summary>
    public const string ValueTooLong = "INS3021";
    /// <summary>A service definition is not valid.</summary>
    public const string InvalidService = "INS3022";
    /// <summary>Warning: a property with an empty value was not written.</summary>
    public const string EmptyPropertyValue = "INS3023";
    /// <summary>A source file could not be read.</summary>
    public const string FileUnreadable = "INS3024";
    /// <summary>A shortcut definition is not valid.</summary>
    public const string InvalidShortcut = "INS3025";
    /// <summary>The Embedded UI handler DLL for the package platform was not found.</summary>
    public const string EmbeddedUiMissing = "INS3026";
    /// <summary>Warning: the modern UI is not available for this platform, so the classic dialogs are used.</summary>
    public const string EmbeddedUiFallback = "INS3027";
    /// <summary>The native custom action DLL for the package platform was not found.</summary>
    public const string NativeDllMissing = "INS3028";
    /// <summary>The logo or license file is missing or not usable.</summary>
    public const string InvalidUiResource = "INS3029";
    /// <summary>A firewall rule, URL reservation, scheduled task or config edit is not valid.</summary>
    public const string InvalidNativeAction = "INS3030";
    /// <summary>A permission entry is not valid or refers to something that is not packaged.</summary>
    public const string InvalidPermission = "INS3031";
    /// <summary>Warning: Everyone is granted full control.</summary>
    public const string PermissionEveryoneFull = "INS3032";
    /// <summary>Warning: Users can modify a Program Files folder that contains executables.</summary>
    public const string PermissionWritableProgramFiles = "INS3033";
    /// <summary>Warning: a service runs as LocalSystem from a folder that ordinary users can write to.</summary>
    public const string PermissionSystemServiceWritable = "INS3034";
    /// <summary>Warning: Users, Everyone or Authenticated Users can change permissions or take ownership.</summary>
    public const string PermissionChangeSecurity = "INS3035";
    /// <summary>Warning: a protected raw SDDL DACL lacks full control for SYSTEM or Administrators.</summary>
    public const string PermissionRawSddlLockout = "INS3036";
    /// <summary>A native action text has a property reference in a column that is never expanded, a bad path reference or a control character.</summary>
    public const string NativeReferenceNotExpanded = "INS3037";
    /// <summary>Warning: a firewall program, scheduled task action or config file is in a folder that ordinary users can write to.</summary>
    public const string NativeTargetUserWritable = "INS3038";
    /// <summary>Warning: a raw SDDL grants write, delete or change-permission rights to an account that is not SYSTEM, Administrators or a service.</summary>
    public const string PermissionRawSddlNonAdmin = "INS3039";
    /// <summary>Warning: a junction or symbolic link inside a source folder was not followed.</summary>
    public const string LinkSkipped = "INS3184";
    /// <summary>Warning: a file set source resolves outside the project folder.</summary>
    public const string SourceOutsideProject = "INS3185";
    /// <summary>The payload has too many files or bytes for one cabinet.</summary>
    public const string CabinetLimit = "INS3186";
    /// <summary>Unexpected internal failure while building.</summary>
    public const string InternalError = "INS3099";
}
