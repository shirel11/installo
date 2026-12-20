using System.Text.Json;
using System.Text.Json.Serialization;

namespace Installo.Core.Bundle;

/// <summary>Product identity inside the bundle manifest.</summary>
/// <param name="Name">Product name.</param>
/// <param name="Version">Product version.</param>
/// <param name="Manufacturer">Company name.</param>
/// <param name="Language">Language LCID (1037 Hebrew turns on right to left).</param>
/// <param name="Platform"><c>x86</c>, <c>x64</c> or <c>arm64</c>.</param>
/// <param name="Scope"><c>perMachine</c>, <c>perUser</c> or <c>dual</c>.</param>
/// <param name="UpgradeCode">UpgradeCode GUID text.</param>
public sealed record BundleProduct(string Name, string Version, string Manufacturer, int Language, string Platform, string Scope, string UpgradeCode);

/// <summary>Look of the bootstrapper window.</summary>
/// <param name="Accent">Accent color as <c>#RRGGBB</c>, or null to follow the Windows accent color.</param>
public sealed record BundleUi(string? Accent);

/// <summary>The MSI payload (always embedded).</summary>
/// <param name="Payload">Entry name inside the container.</param>
/// <param name="FileName">File name used when the MSI is extracted.</param>
/// <param name="Size">Size in bytes.</param>
/// <param name="Sha256">SHA-256, lower hex.</param>
public sealed record BundleMsi(string Payload, string FileName, long Size, string Sha256);

/// <summary>A prerequisite as the bootstrapper sees it.</summary>
/// <param name="Id">Canonical catalog id.</param>
/// <param name="DisplayName">Name shown to the user.</param>
/// <param name="Optional">The user may untick it.</param>
/// <param name="Url">Download link (used when <paramref name="Payload"/> is null).</param>
/// <param name="Sha256">Expected hash, lower hex; null means verify by signer instead.</param>
/// <param name="Signers">Accepted signer names.</param>
/// <param name="FileName">File name used for the download.</param>
/// <param name="Args">Silent arguments.</param>
/// <param name="SuccessExitCodes">Exit codes that count as success.</param>
/// <param name="RebootExitCodes">Success codes that require a restart.</param>
/// <param name="RequiresAdmin">Needs an elevated process.</param>
/// <param name="Detection">Detection rules.</param>
/// <param name="Payload">Entry name inside the container when embedded (offline), otherwise null.</param>
/// <param name="Size">Embedded size in bytes, or 0.</param>
/// <param name="Kind"><c>exe</c>, <c>msi</c>, <c>msu</c> or <c>driver</c> (decides how the payload is run).</param>
/// <param name="VerifyAfterReboot">Detection failing after a restart-required result is a warning plus a restart prompt, not an error.</param>
/// <param name="Files">Driver only: every embedded entry of the driver folder (<see cref="Payload"/> is the .inf).</param>
/// <param name="ExpectedProduct">Unpinned download: product family (<c>|</c> separated alternatives) the version resource must show, see <see cref="PrerequisiteEntry.ExpectedProduct"/>.</param>
public sealed record BundlePrerequisite(
    string Id,
    string DisplayName,
    bool Optional,
    string Url,
    string? Sha256,
    IReadOnlyList<string> Signers,
    string FileName,
    string Args,
    IReadOnlyList<long> SuccessExitCodes,
    IReadOnlyList<long> RebootExitCodes,
    bool RequiresAdmin,
    DetectionSpec Detection,
    string? Payload,
    long Size,
    string Kind = "exe",
    bool VerifyAfterReboot = false,
    IReadOnlyList<string>? Files = null,
    string? ExpectedProduct = null);

/// <summary>The Apps &amp; Features entry of a chained bundle, and its identity across versions.</summary>
/// <param name="BundleId">Registry key name (a GUID in braces), stable for one bundle version.</param>
/// <param name="UpgradeCode">Same for every version of the bundle; setup.exe finds older and newer versions by it.</param>
/// <param name="Version">Bundle version (the product version).</param>
/// <param name="DisplayName">Name in Apps &amp; Features.</param>
/// <param name="Publisher">Publisher in Apps &amp; Features.</param>
/// <param name="PerUser">Registered for the current user (HKCU) instead of the machine.</param>
public sealed record BundleRegistration(string BundleId, string UpgradeCode, string Version, string DisplayName, string Publisher, bool PerUser);

/// <summary>When a chain package applies; every part that is set must hold.</summary>
/// <param name="Arch">Windows architectures (x86, x64, arm64); empty means any.</param>
/// <param name="MinOsBuild">Lowest Windows build, 0 means any.</param>
/// <param name="Property">NAME or NAME=value from the setup.exe command line, or null.</param>
public sealed record BundleCondition(IReadOnlyList<string> Arch, int MinOsBuild, string? Property);

/// <summary>An msiexec property of a chain package.</summary>
public sealed record BundleProperty(string Name, string Value);

/// <summary>A chain package as setup.exe sees it. Field names match <see cref="BundlePrerequisite"/> where they mean the same.</summary>
/// <param name="Id">Stable id; <c>product</c> is the main MSI (its file is <see cref="BundleManifest.Msi"/>).</param>
/// <param name="DisplayName">Name in the progress window.</param>
/// <param name="Kind"><c>msi</c>, <c>msp</c>, <c>exe</c> or <c>product</c>.</param>
/// <param name="Payload">Entry name when embedded, else null (downloaded from <paramref name="Url"/>).</param>
/// <param name="FileName">File name in the work folder.</param>
/// <param name="Size">Size in bytes.</param>
/// <param name="Sha256">SHA-256, lower hex.</param>
/// <param name="Url">Download link, or empty.</param>
/// <param name="Args">exe: install arguments; msi/msp: extra msiexec arguments.</param>
/// <param name="UninstallArgs">exe: uninstall arguments; empty means the bundle never removes it.</param>
/// <param name="RepairArgs">exe: repair arguments; empty means repair skips it.</param>
/// <param name="Properties">msi/msp: properties for msiexec.</param>
/// <param name="ProductCode">msi and product: the ProductCode.</param>
/// <param name="PatchCode">msp: the patch code.</param>
/// <param name="TargetProductCodes">msp: the products it patches.</param>
/// <param name="Vital">Failure stops setup and rolls back this run.</param>
/// <param name="Visible">msi: keep its own Apps &amp; Features entry.</param>
/// <param name="When">Install condition, or null.</param>
/// <param name="SuccessExitCodes">Exit codes that mean success.</param>
/// <param name="RebootExitCodes">Success codes that need a restart.</param>
/// <param name="Detection">Detection rules (empty: msi by ProductCode, msp by patch code, exe never detected).</param>
public sealed record BundlePackage(
    string Id,
    string DisplayName,
    string Kind,
    string? Payload,
    string FileName,
    long Size,
    string? Sha256,
    string Url,
    string Args,
    string UninstallArgs,
    string RepairArgs,
    IReadOnlyList<BundleProperty> Properties,
    string? ProductCode,
    string? PatchCode,
    IReadOnlyList<string> TargetProductCodes,
    bool Vital,
    bool Visible,
    BundleCondition? When,
    IReadOnlyList<long> SuccessExitCodes,
    IReadOnlyList<long> RebootExitCodes,
    DetectionSpec Detection);

/// <summary>The manifest stored as <c>manifest.json</c> in the bundle container.</summary>
/// <param name="Format">Manifest format: 1 (prerequisites and the MSI), 2 when there is a <paramref name="Chain"/> (an older setup.exe refuses it).</param>
/// <param name="Product">Product identity.</param>
/// <param name="Ui">Window look.</param>
/// <param name="Msi">The embedded MSI.</param>
/// <param name="Prerequisites">Prerequisites in install order.</param>
/// <param name="Registration">Apps &amp; Features entry and upgrade identity; only with a chain.</param>
/// <param name="Chain">Packages in install order after the prerequisites, the main MSI included; null without a chain.</param>
public sealed record BundleManifest(int Format, BundleProduct Product, BundleUi Ui, BundleMsi Msi, IReadOnlyList<BundlePrerequisite> Prerequisites,
    BundleRegistration? Registration = null, IReadOnlyList<BundlePackage>? Chain = null)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>Serializes to UTF-8 JSON.</summary>
    public byte[] ToJsonBytes() => JsonSerializer.SerializeToUtf8Bytes(this, Options);

    /// <summary>Reads a manifest.</summary>
    public static BundleManifest FromJson(ReadOnlySpan<byte> utf8) =>
        JsonSerializer.Deserialize<BundleManifest>(utf8, Options) ?? throw new InvalidDataException("The bundle manifest is empty.");
}
