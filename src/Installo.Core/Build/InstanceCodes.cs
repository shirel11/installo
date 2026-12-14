namespace Installo.Core.Build;

/// <summary>Diagnostic codes of the <c>instances</c> section: INS1160-INS1169 (YAML), INS3190-INS3199 (builder), INS4190-INS4199 (lint).</summary>
public static class InstanceCodes
{
    /// <summary>The instance <c>property</c> is missing, not a valid public property name, reserved, or the same as a project property.</summary>
    public const string InvalidProperty = "INS1160";

    /// <summary>An instance <c>id</c> is missing, too long (20 characters), or uses characters other than letters, digits and '_'.</summary>
    public const string InvalidId = "INS1161";

    /// <summary>The same instance <c>id</c> is listed twice (ids are compared without regard to case).</summary>
    public const string DuplicateId = "INS1162";

    /// <summary><c>instances</c> is present but has no <c>list</c> entries, or has <c>list</c> without <c>property</c>.</summary>
    public const string EmptyList = "INS1163";

    /// <summary>An instance <c>productName</c> is blank or longer than 255 characters, or an <c>installDir</c> is blank.</summary>
    public const string InvalidText = "INS1164";

    /// <summary>The <c>installDir</c> of an instance is not valid, or uses another root folder or another number of folders than the top level <c>installDir</c>.</summary>
    public const string InvalidInstallDir = "INS3190";

    /// <summary>An instance transform could not be created or embedded in the MSI.</summary>
    public const string TransformFailed = "INS3191";

    /// <summary>An instance installs into the same folder as the default instance or another instance, so they would overwrite each other's files.</summary>
    public const string SameInstallDir = "INS3192";

    /// <summary>An instance has the same product name as the default instance or another instance, so Add or remove programs shows identical entries.</summary>
    public const string SameProductName = "INS3193";

    /// <summary>The product has a fixed <c>productCode</c> (minor upgrade mode). Instance product codes are derived from it, but instances do not take part in minor upgrades or patches.</summary>
    public const string FixedProductCode = "INS3194";

    /// <summary>How to install, maintain and remove each instance (information).</summary>
    public const string Usage = "INS3195";

    /// <summary>A service name does not contain the instance property, so every instance would install a service with the same name.</summary>
    public const string ServiceName = "INS4190";

    /// <summary>A firewall rule name is the same in every instance.</summary>
    public const string FirewallName = "INS4191";

    /// <summary>A registry key is the same in every instance (it does not contain the instance property).</summary>
    public const string RegistryKey = "INS4192";

    /// <summary>A scheduled task, URL reservation or Event Log source is machine-wide and the same in every instance.</summary>
    public const string MachineWideName = "INS4193";

    /// <summary>An IIS application pool or site name is the same in every instance.</summary>
    public const string IisName = "INS4194";

    /// <summary>A file association or URL protocol is registered by every instance; the last one installed wins.</summary>
    public const string ShellRegistration = "INS4195";

    /// <summary>A machine-wide environment variable is changed by every instance.</summary>
    public const string EnvironmentName = "INS4196";

    /// <summary>Shortcuts are named the same in every instance and the instance keeps the product name, so Start menu and desktop entries clash.</summary>
    public const string ShortcutName = "INS4197";
}
