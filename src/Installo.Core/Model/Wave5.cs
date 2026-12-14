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

/// <summary>Bootstrapper (setup.exe) settings (YAML <c>bundle:</c>). A bundle is produced when prerequisites exist.</summary>
/// <param name="Offline">Embed every prerequisite payload so setup.exe works without internet.</param>
/// <param name="FileName">Output name, default <c>&lt;ProductName&gt;-&lt;Version&gt;-&lt;platform&gt;-setup.exe</c>.</param>
public sealed record BundleSpec(bool Offline = false, string? FileName = null, string? Accent = null);

/// <summary>A custom wizard page built from fields (YAML <c>pages:</c>).</summary>
/// <param name="Id">Page id (identifier).</param>
/// <param name="Title">Page title.</param>
/// <param name="Description">Optional subtitle.</param>
/// <param name="When">Optional MSI condition, for example <c>&amp;Server=3</c> or a field condition like <c>DB_AUTH = "SQL"</c>.</param>
/// <param name="Fields">Inputs on the page, in order.</param>
/// <param name="Actions">Buttons that run a built-in check.</param>
public sealed record PageSpec(
    string Id,
    string Title,
    string? Description,
    string? When,
    IReadOnlyList<FieldSpec> Fields,
    IReadOnlyList<PageActionSpec> Actions);

/// <summary>Input type of a <see cref="FieldSpec"/>.</summary>
public enum FieldType
{
    /// <summary>Single line text.</summary>
    Text,
    /// <summary>Masked text; the property is hidden from logs.</summary>
    Password,
    /// <summary>Integer with optional Min/Max.</summary>
    Number,
    /// <summary>TCP port 1 to 65535.</summary>
    Port,
    /// <summary>Folder path with a Browse button.</summary>
    Path,
    /// <summary>One of Options (radio buttons or a combo box).</summary>
    Choice,
    /// <summary>Boolean; the property is "1" when checked and empty otherwise.</summary>
    Checkbox,
    /// <summary>URL.</summary>
    Url,
    /// <summary>E-mail address.</summary>
    Email,
}

/// <summary>One input on a custom page. Its value is stored in the public property <see cref="Id"/>.</summary>
/// <param name="Id">Public property name (upper case), passable on the command line for silent installs.</param>
/// <param name="Label">Label shown next to the input.</param>
/// <param name="Type">Input type.</param>
/// <param name="Default">Default value.</param>
/// <param name="Required">The page cannot continue while empty.</param>
/// <param name="When">Show only when this condition holds, for example <c>DB_AUTH = "SQL"</c>.</param>
/// <param name="Options">Values for <see cref="FieldType.Choice"/>.</param>
/// <param name="Pattern">Regular expression the value must match.</param>
/// <param name="Min">Minimum for Number.</param>
/// <param name="Max">Maximum for Number.</param>
/// <param name="Hint">Help text under the input.</param>
public sealed record FieldSpec(
    string Id,
    string Label,
    FieldType Type,
    string? Default = null,
    bool Required = false,
    string? When = null,
    IReadOnlyList<string>? Options = null,
    string? Pattern = null,
    int? Min = null,
    int? Max = null,
    string? Hint = null);

/// <summary>A button on a custom page that runs a built-in check against the entered values.</summary>
/// <param name="Label">Button text.</param>
/// <param name="Run">test-sql, test-port, test-http or test-path.</param>
/// <param name="Arguments">Check arguments with property references, for example <c>Server=[DB_SERVER];Database=[DB_NAME]</c>.</param>
public sealed record PageActionSpec(string Label, string Run, string? Arguments = null);
