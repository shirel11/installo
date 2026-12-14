namespace Installo.Core.Build;

/// <summary>Diagnostic codes of the <c>com</c> section: INS1140-INS1148 (YAML), INS3170-INS3171 (builder), INS4170-INS4171 (lint).</summary>
public static class ComCodes
{
    /// <summary>A <c>file</c> or <c>helpDirectory</c> is blank, absolute, contains '..' or characters Windows does not allow.</summary>
    public const string InvalidFile = "INS1140";

    /// <summary>A <c>progId</c> or <c>versionIndependentProgId</c> is not <c>Component.Name</c> (letters, digits, '_' and dots, at most 39 characters), or the second one has no first.</summary>
    public const string InvalidProgId = "INS1141";

    /// <summary>A class id, library id or interface id is not a GUID, or is used twice.</summary>
    public const string InvalidOrDuplicateId = "INS1142";

    /// <summary>The .NET fields do not fit: <c>dotnet</c> needs <c>assembly</c> and <c>class</c> and an in-process server; the fields are not allowed without <c>dotnet</c>.</summary>
    public const string DotNetFields = "INS1143";

    /// <summary>A type library <c>version</c> is not <c>major.minor</c> (two numbers from 0 to 65535), or <c>language</c> is not a whole number.</summary>
    public const string InvalidTypeLibVersion = "INS1144";

    /// <summary>A class or interface names a <c>typeLib</c> that is not declared in <c>com.typeLibs</c>.</summary>
    public const string UnknownTypeLib = "INS1145";

    /// <summary>An interface has no <c>typeLib</c> or no <c>name</c> (the name is checked too: no line break).</summary>
    public const string InterfaceIncomplete = "INS1146";

    /// <summary>The <c>type</c> does not fit the server file (inprocServer32 needs .dll or .ocx, localServer32 needs .exe), or it cannot be derived from the extension.</summary>
    public const string ServerTypeMismatch = "INS1147";

    /// <summary>A <c>threadingModel</c> is given for a local server, which has none.</summary>
    public const string ThreadingModelOnLocalServer = "INS1148";

    /// <summary>The server file of a class or the file of a type library is not among the installed files.</summary>
    public const string FileNotInstalled = "INS3170";

    /// <summary>A ProgId is also registered by another COM entry (class ProgId used twice or equal to a version independent ProgId).</summary>
    public const string DuplicateProgId = "INS3171";

    /// <summary>A per-user package registers COM entries under HKCU (information).</summary>
    public const string PerUserCom = "INS4170";

    /// <summary>A .NET class is registered through mscoree.dll with a CodeBase (information): the assembly must be COM visible and its name must match.</summary>
    public const string DotNetClass = "INS4171";
}
