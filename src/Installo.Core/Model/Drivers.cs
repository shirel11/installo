namespace Installo.Core.Model;

/// <summary>
/// A device driver package that is installed with <c>pnputil</c> (YAML <c>drivers:</c>). Per-machine packages only. The published
/// name Windows gives the package (<c>oem12.inf</c>) is remembered in the registry so uninstall removes exactly that package.
/// </summary>
/// <param name="Inf">Installed <c>.inf</c> file, relative to the install folder (the files next to it must be installed too).</param>
/// <param name="Feature">Feature whose install state also decides (null: the whole product).</param>
public sealed record DriverSpec(string Inf, string? Feature = null);
