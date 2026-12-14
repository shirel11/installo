namespace Installo.Core.Model;

/// <summary>Kind of COM server that a <see cref="ComClassSpec"/> points to.</summary>
public enum ComServerType
{
    /// <summary>In-process server (a DLL or OCX): <c>InprocServer32</c>.</summary>
    InprocServer32,
    /// <summary>Out-of-process server (an EXE): <c>LocalServer32</c>.</summary>
    LocalServer32,
}

/// <summary>Threading model written as <c>ThreadingModel</c> of an in-process server.</summary>
public enum ComThreadingModel
{
    /// <summary>Single-threaded apartment (default).</summary>
    Apartment,
    /// <summary>Multi-threaded apartment only.</summary>
    Free,
    /// <summary>Either apartment type.</summary>
    Both,
    /// <summary>Neutral apartment.</summary>
    Neutral,
}

/// <summary>A COM class registration (YAML <c>com.classes</c>).</summary>
/// <param name="Clsid">Class id.</param>
/// <param name="File">Installed server file, relative to the install folder.</param>
/// <param name="Type">Server kind.</param>
/// <param name="ThreadingModel">Threading model (in-process servers only).</param>
/// <param name="ProgId">ProgId, or null for none.</param>
/// <param name="VersionIndependentProgId">Version independent ProgId (needs <paramref name="ProgId"/>), or null.</param>
/// <param name="Description">Description of the class (default value of the CLSID key), or null.</param>
/// <param name="TypeLib">Id of a type library declared in <c>com.typeLibs</c>, or null.</param>
/// <param name="DotNet">True for a managed class: the server is <c>mscoree.dll</c> and the assembly is named by the other fields.</param>
/// <param name="Assembly">Full assembly name of a .NET class.</param>
/// <param name="Class">Full type name of a .NET class.</param>
/// <param name="RuntimeVersion">CLR version of a .NET class (default <c>v4.0.30319</c>).</param>
public sealed record ComClassSpec(
    Guid Clsid,
    string File,
    ComServerType Type,
    ComThreadingModel ThreadingModel = ComThreadingModel.Apartment,
    string? ProgId = null,
    string? VersionIndependentProgId = null,
    string? Description = null,
    Guid? TypeLib = null,
    bool DotNet = false,
    string? Assembly = null,
    string? Class = null,
    string? RuntimeVersion = null);

/// <summary>A type library registration (YAML <c>com.typeLibs</c>).</summary>
/// <param name="Id">Library id (LIBID).</param>
/// <param name="File">Installed file that holds the library (.tlb, .dll, .exe, .ocx), relative to the install folder.</param>
/// <param name="Major">Major version.</param>
/// <param name="Minor">Minor version.</param>
/// <param name="Language">Locale id (LCID), 0 for neutral.</param>
/// <param name="Description">Description, or null.</param>
/// <param name="HelpDirectory">Installed folder with the help files, relative to the install folder, or null.</param>
public sealed record ComTypeLibSpec(
    Guid Id,
    string File,
    int Major,
    int Minor,
    int Language = 0,
    string? Description = null,
    string? HelpDirectory = null);

/// <summary>An interface registration for marshalling (YAML <c>com.interfaces</c>).</summary>
/// <param name="Iid">Interface id.</param>
/// <param name="Name">Interface name.</param>
/// <param name="TypeLib">Id of the type library (declared in <c>com.typeLibs</c>) that describes the interface.</param>
/// <param name="ProxyStub">Class id of the proxy and stub; default is the OLE Automation marshaler.</param>
public sealed record ComInterfaceSpec(Guid Iid, string Name, Guid TypeLib, Guid? ProxyStub = null)
{
    /// <summary>Class id of the OLE Automation marshaler, the default proxy and stub.</summary>
    public static readonly Guid AutomationProxyStub = new("00020424-0000-0000-C000-000000000046");
}

/// <summary>COM registration of the package (YAML <c>com:</c>): classes, type libraries and interfaces, written as plain Registry rows.</summary>
public sealed record ComSpec
{
    /// <summary>Classes.</summary>
    public IReadOnlyList<ComClassSpec> Classes { get; init; } = [];

    /// <summary>Type libraries.</summary>
    public IReadOnlyList<ComTypeLibSpec> TypeLibs { get; init; } = [];

    /// <summary>Interfaces.</summary>
    public IReadOnlyList<ComInterfaceSpec> Interfaces { get; init; } = [];

    /// <summary>True when nothing is registered.</summary>
    public bool IsEmpty => Classes.Count == 0 && TypeLibs.Count == 0 && Interfaces.Count == 0;
}
