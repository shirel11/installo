namespace Installo.Core.Model;

/// <summary>A complete Installo project (schema version 1) as read from YAML.</summary>
/// <param name="SchemaVersion">YAML format version.</param>
/// <param name="Product">Product identity.</param>
/// <param name="Platform">Target architecture.</param>
/// <param name="Scope">Install scope.</param>
/// <param name="InstallDir">Install directory template.</param>
/// <param name="Files">File sets.</param>
/// <param name="Shortcuts">Shortcuts.</param>
/// <param name="Registry">Registry values.</param>
/// <param name="Environment">Environment variables.</param>
/// <param name="Services">Windows services.</param>
/// <param name="Features">Features; always at least one (the implicit <c>Main</c> when none were declared).</param>
/// <param name="Upgrade">Upgrade behaviour.</param>
/// <param name="Properties">Extra MSI properties.</param>
/// <param name="ProjectDirectory">Folder of the YAML file; relative paths resolve against it.</param>
public sealed record InstalloProject(
    int SchemaVersion,
    ProductInfo Product,
    Platform Platform,
    InstallScope Scope,
    string InstallDir,
    IReadOnlyList<FileSet> Files,
    IReadOnlyList<ShortcutSpec> Shortcuts,
    IReadOnlyList<RegistrySpec> Registry,
    IReadOnlyList<EnvironmentSpec> Environment,
    IReadOnlyList<ServiceSpec> Services,
    IReadOnlyList<FeatureSpec> Features,
    UpgradeSpec Upgrade,
    IReadOnlyDictionary<string, string> Properties,
    string ProjectDirectory)
{
    /// <summary>The only schema version understood today.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Default install directory template.</summary>
    public const string DefaultInstallDir = @"[ProgramFiles]\[Manufacturer]\[ProductName]";
}
