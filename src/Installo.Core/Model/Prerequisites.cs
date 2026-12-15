namespace Installo.Core.Model;

/// <summary>
/// A prerequisite installed by the bootstrapper before the MSI (YAML <c>prerequisites:</c>). Either a catalog entry (only
/// <paramref name="Id"/>) or a custom entry (<see cref="Name"/> plus one of <see cref="Source"/>, <see cref="Url"/>, <see cref="Driver"/>).
/// </summary>
/// <param name="Id">Catalog id, for example <c>dotnet-desktop-10</c>, <c>aspnetcore-10</c>, <c>vcredist-2022</c>, <c>webview2</c>. For a custom entry: <c>custom-&lt;slug of name&gt;</c>.</param>
/// <param name="Optional">When true the user may skip it on the prerequisites page.</param>
public sealed record PrerequisiteSpec(string Id, bool Optional = false)
{
    /// <summary>Custom entry: display name. Null for catalog entries.</summary>
    public string? Name { get; init; }

    /// <summary>Custom entry: exe, msi or msu file (relative to the project folder) embedded in setup.exe.</summary>
    public string? Source { get; init; }

    /// <summary>Custom entry: https download link (needs <see cref="Sha256"/>); embedded instead when the bundle is offline.</summary>
    public string? Url { get; init; }

    /// <summary>Custom entry: pinned SHA-256 of the download (lower hex).</summary>
    public string? Sha256 { get; init; }

    /// <summary>Custom entry: <c>exe</c>, <c>msi</c> or <c>msu</c> (derived from the file name when not given).</summary>
    public string? Type { get; init; }

    /// <summary>Driver entry: the .inf file (relative to the project folder); its whole folder is embedded.</summary>
    public string? Driver { get; init; }

    /// <summary>Custom entry: installer arguments (msi defaults to <c>/qn /norestart</c>).</summary>
    public string? Arguments { get; init; }

    /// <summary>Custom entry: exit codes that mean success. Empty means the default for the kind.</summary>
    public IReadOnlyList<long> SuccessCodes { get; init; } = [];

    /// <summary>Custom entry: success codes that mean a restart is needed. Empty means the default for the kind.</summary>
    public IReadOnlyList<long> RebootCodes { get; init; } = [];

    /// <summary>Custom entry: detection rules (empty means the entry cannot be verified and is always installed).</summary>
    public IReadOnlyList<Installo.Core.Bundle.DetectionRule> Detect { get; init; } = [];

    /// <summary>Custom entry: true when one passing rule is enough (<c>detect: { any: [...] }</c>).</summary>
    public bool DetectAny { get; init; }

    /// <summary>Custom entry: the installer needs elevation (default true).</summary>
    public bool RequiresAdmin { get; init; } = true;

    /// <summary>When detection still fails after a 3010/1641 result, warn and force a restart prompt instead of failing.</summary>
    public bool VerifyAfterReboot { get; init; }

    /// <summary>True for entries that are not in the catalog.</summary>
    public bool IsCustom => Name is not null;
}
