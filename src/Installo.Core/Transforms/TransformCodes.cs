namespace Installo.Core.Transforms;

/// <summary>Diagnostic codes produced by transform creation and inspection (INS6100 to INS6199).</summary>
public static class TransformCodes
{
    /// <summary>A property name is not public (it contains lower case letters or invalid characters).</summary>
    public const string InvalidPropertyName = "INS6101";
    /// <summary>A property is used by a custom action but is not listed in SecureCustomProperties.</summary>
    public const string PropertyNotSecure = "INS6102";
    /// <summary>A property is not defined in the MSI, so nothing may read it.</summary>
    public const string PropertyUnknown = "INS6103";
    /// <summary>A feature to disable does not exist in the MSI.</summary>
    public const string FeatureNotFound = "INS6105";
    /// <summary>The modified database has no differences, so no transform was written.</summary>
    public const string NoChanges = "INS6106";
    /// <summary>An MSI or MST could not be read or written.</summary>
    public const string Unreadable = "INS6107";
    /// <summary>The transform could not be applied to the MSI.</summary>
    public const string ApplyFailed = "INS6108";
    /// <summary>ICE validation of the transformed database could not run.</summary>
    public const string ValidationUnavailable = "INS6109";
    /// <summary>A request option is invalid (for example no change was requested).</summary>
    public const string InvalidRequest = "INS6110";
    /// <summary>A property was given an empty value, which removes it from the Property table.</summary>
    public const string PropertyRemoved = "INS6111";
    /// <summary>The YAML <c>transforms:</c> section is not valid.</summary>
    public const string InvalidTransformSection = "INS1386";
    /// <summary>A registry value that a transform removes or changes is not in the MSI.</summary>
    public const string RegistryValueNotFound = "INS6150";
    /// <summary>A shortcut that a transform removes is not in the MSI.</summary>
    public const string ShortcutNotFound = "INS6151";
    /// <summary>A file that a transform disables is not in the MSI, or the name matches more than one file.</summary>
    public const string FileNotFound = "INS6152";
    /// <summary>A disabled file shares its component with other files, which are disabled too.</summary>
    public const string FileSharesComponent = "INS6153";
}
