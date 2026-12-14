namespace Installo.Core.Model;

/// <summary>
/// An ETW provider manifest registered with <c>wevtutil.exe im</c> at install and <c>wevtutil.exe um</c> at uninstall
/// (YAML <c>instrumentation.etwManifests</c>).
/// </summary>
/// <param name="Manifest">Installed manifest (<c>.man</c> or <c>.xml</c>), relative to the install folder.</param>
/// <param name="ResourceFile">Installed resource DLL passed as <c>/rf</c> and <c>/mf</c>. Null: the paths written in the manifest are used.</param>
/// <param name="Feature">Feature whose install state also decides (null: the whole product).</param>
/// <param name="DuringUpgrade">Also unregister when a major upgrade removes the old version (default: skipped).</param>
public sealed record EtwManifestSpec(string Manifest, string? ResourceFile = null, string? Feature = null, bool DuringUpgrade = false);

/// <summary>
/// A performance counter manifest registered with <c>lodctr.exe /m</c> at install and <c>unlodctr.exe /m</c> at uninstall
/// (YAML <c>instrumentation.perfCounters</c>).
/// </summary>
/// <param name="Manifest">Installed manifest (<c>.man</c> or <c>.xml</c>) with a counters section, relative to the install folder.</param>
/// <param name="Feature">Feature whose install state also decides (null: the whole product).</param>
/// <param name="DuringUpgrade">Also unregister when a major upgrade removes the old version (default: skipped).</param>
public sealed record PerfCounterSpec(string Manifest, string? Feature = null, bool DuringUpgrade = false);

/// <summary>ETW manifests and performance counters (YAML <c>instrumentation:</c>).</summary>
public sealed record InstrumentationSpec
{
    /// <summary>ETW provider manifests.</summary>
    public IReadOnlyList<EtwManifestSpec> EtwManifests { get; init; } = [];

    /// <summary>Performance counter manifests.</summary>
    public IReadOnlyList<PerfCounterSpec> PerfCounters { get; init; } = [];
}
