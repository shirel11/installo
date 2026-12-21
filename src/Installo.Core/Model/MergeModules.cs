namespace Installo.Core.Model;

/// <summary>A merge module (.msm) whose components are merged into the package (YAML <c>mergeModules:</c>).</summary>
/// <param name="File">The .msm file, relative to the YAML file.</param>
/// <param name="Feature">Feature id that installs the module components; null means the main feature.</param>
/// <param name="Directory">Where the module's root folder goes: <c>INSTALLDIR</c> (default when null) or a folder path below it, for example <c>shared\lib</c>.</param>
/// <param name="Language">Required module language (LCID); 0 accepts the language the module has.</param>
public sealed record MergeModuleSpec(string File, string? Feature = null, string? Directory = null, int Language = 0)
{
    /// <summary>The directory value that means the install folder.</summary>
    public const string InstallDirectory = "INSTALLDIR";

    /// <summary>Values for the ModuleConfiguration items of a configurable module (YAML <c>configuration:</c>), by item name.</summary>
    public IReadOnlyDictionary<string, string> Configuration { get; init; } = NoConfiguration;

    /// <summary>The shared empty configuration (so specs without one compare equal).</summary>
    public static readonly IReadOnlyDictionary<string, string> NoConfiguration = new SortedDictionary<string, string>(StringComparer.Ordinal);
}

/// <summary>Builds a merge module (.msm) instead of a product package (YAML <c>module:</c>, used in place of <c>product:</c>).</summary>
/// <param name="Id">Module name, the first part of the ModuleID (letters, digits, '_' and '.', up to 34 characters).</param>
/// <param name="Guid">Module GUID: generate it once and never change it. It suffixes every identifier and seeds the component GUIDs.</param>
/// <param name="Version">Module version (ModuleSignature.Version).</param>
/// <param name="Manufacturer">Author written into the summary information.</param>
/// <param name="Language">Module language (LCID); 0 is language neutral.</param>
public sealed record ModuleSpec(string Id, Guid Guid, string Version, string Manufacturer, int Language = 0)
{
    /// <summary>Optional description (summary Comments).</summary>
    public string? Description { get; init; }

    /// <summary>Modules that must be merged together with this one (ModuleDependency).</summary>
    public IReadOnlyList<ModuleReference> Dependencies { get; init; } = [];

    /// <summary>Modules that must not be merged together with this one (ModuleExclusion).</summary>
    public IReadOnlyList<ModuleReference> Exclusions { get; init; } = [];

    /// <summary>The ModuleID: the name, a dot and the GUID with underscores.</summary>
    public string ModuleId => Id + "." + Suffix;

    /// <summary>The GUID as it ends module identifiers: upper case, underscores instead of dashes.</summary>
    public string Suffix => Guid.ToString("D").ToUpperInvariant().Replace('-', '_');
}

/// <summary>Another merge module named by a dependency or exclusion.</summary>
/// <param name="ModuleId">Its ModuleID (<c>Name.GUID</c>; dashes in the GUID become underscores).</param>
/// <param name="Language">Its language; 0 for any.</param>
/// <param name="MinVersion">Dependency: the lowest version needed. Exclusion: the lowest excluded version.</param>
/// <param name="MaxVersion">Exclusion only: the highest excluded version.</param>
public sealed record ModuleReference(string ModuleId, int Language = 0, string? MinVersion = null, string? MaxVersion = null);
