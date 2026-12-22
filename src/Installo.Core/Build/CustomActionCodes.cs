namespace Installo.Core.Build;

/// <summary>Diagnostic codes of the <c>customActions</c> section: INS1360-INS1374 (YAML), INS3360-INS3369 (builder), INS4360, INS4361, INS4363, INS4364 (lint).</summary>
public static class CustomActionCodes
{
    /// <summary>The entry does not set exactly one of <c>dll</c>, <c>exe</c>, <c>dotnet</c>, <c>setProperty</c>, <c>setDirectory</c>.</summary>
    public const string InvalidKind = "INS1360";

    /// <summary>The <c>id</c> is missing, not a valid MSI identifier, reserved or used twice.</summary>
    public const string InvalidId = "INS1361";

    /// <summary>A required companion key is missing (<c>entry</c> for <c>dll</c> and <c>dotnet</c>, <c>value</c> for the set kinds) or one is not allowed for the kind.</summary>
    public const string MissingOrExtraKey = "INS1362";

    /// <summary>The <c>execute</c> value does not fit the kind (for example a set kind that is not immediate).</summary>
    public const string InvalidExecute = "INS1363";

    /// <summary>The <c>sequence</c> value does not fit (ui or both for an action that is not immediate).</summary>
    public const string InvalidSequence = "INS1364";

    /// <summary><c>before</c> and <c>after</c> are both set, or one names an unknown or invalid action.</summary>
    public const string InvalidPlacement = "INS1365";

    /// <summary>A <c>when</c> value is invalid.</summary>
    public const string InvalidWhen = "INS1366";

    /// <summary>A <c>condition</c> is not well formed.</summary>
    public const string InvalidCondition = "INS1367";

    /// <summary>The <c>entry</c> is not a valid export name (dll) or <c>Namespace.Type.Method</c> (dotnet).</summary>
    public const string InvalidEntry = "INS1368";

    /// <summary>The <c>data</c> is used on an immediate action, or <c>impersonate</c> on an immediate action.</summary>
    public const string DeferredOnly = "INS1369";

    /// <summary>The file path is blank or has characters Windows does not allow, or the file type is wrong.</summary>
    public const string InvalidFile = "INS1370";

    /// <summary>The <c>dotnet.version</c> is not a supported .NET major version.</summary>
    public const string InvalidDotNetVersion = "INS1371";

    /// <summary>The file of a <c>dll</c>, <c>exe</c> or <c>dotnet</c> action does not exist.</summary>
    public const string FileNotFound = "INS3360";

    /// <summary>The DLL is not a valid PE file, has the wrong architecture or does not export the entry.</summary>
    public const string BadDll = "INS3361";

    /// <summary>The managed host (Installo.ManagedActions) or the native custom action DLL needed by a dotnet action is missing.</summary>
    public const string HostMissing = "INS3362";

    /// <summary>A value, condition or command line is longer than the MSI tables allow.</summary>
    public const string TooLong = "INS3363";

    /// <summary>More actions than the reserved sequence numbers or entry points hold.</summary>
    public const string TooMany = "INS3364";

    /// <summary>The .NET assembly is not a valid managed assembly, or its target framework cannot be read.</summary>
    public const string BadAssembly = "INS3365";

    /// <summary>The packed .NET folder is larger than the supported size.</summary>
    public const string PayloadTooLarge = "INS3366";

    /// <summary>A placement creates a cycle, or there is no free sequence number between the neighbours.</summary>
    public const string NoSlot = "INS3367";

    /// <summary>The managed action needs the .NET runtime, which was added to the prerequisites (information).</summary>
    public const string RuntimeAdded = "INS4360";

    /// <summary>A deferred action runs as LocalSystem in a per-user package.</summary>
    public const string SystemInPerUser = "INS4361";

    /// <summary>A deferred action changes the system without a rollback action (information).</summary>
    public const string NoRollback = "INS4363";

    /// <summary>A native action that runs as LocalSystem in a repair or uninstall gets a property a user can set on the command line.</summary>
    public const string UserValueInMaintenance = "INS4172";

    /// <summary>A .NET action needs the runtime, but no bundle is built, so nothing installs it.</summary>
    public const string RuntimeNotBundled = "INS4364";
}
