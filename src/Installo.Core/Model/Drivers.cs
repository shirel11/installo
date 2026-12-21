namespace Installo.Core.Model;

/// <summary>
/// A device driver package added to the Driver Store by the native driver action (YAML <c>drivers:</c>). Per-machine packages only. The
/// published name Windows gives the package (<c>oem12.inf</c>) is remembered in the registry so uninstall removes exactly that package.
/// </summary>
/// <param name="Inf">Installed <c>.inf</c> file, relative to the install folder (the files next to it must be installed too).</param>
/// <param name="Feature">Feature whose install state decides (null: the driver follows its <c>.inf</c> file).</param>
public sealed record DriverSpec(string Inf, string? Feature = null)
{
    /// <summary>Installs the package on matching devices even when it is not a better match than their current driver.</summary>
    public bool Force { get; init; }

    /// <summary>Only adds the package to the Driver Store; Windows uses it when a matching device is connected.</summary>
    public bool StageOnly { get; init; }
}
