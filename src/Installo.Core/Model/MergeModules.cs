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
}
