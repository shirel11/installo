using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Outputs;
using Installo.Core.Pipeline;
using Installo.Core.Signing;

namespace Installo.Core.Authoring;

/// <summary>Input of <see cref="OutputsOperation.Run"/>.</summary>
/// <param name="MsiPath">The finished MSI.</param>
public sealed record OutputsRequest(string MsiPath)
{
    /// <summary>The project the MSI was built from; null builds a minimal project from the facts stored in the MSI.</summary>
    public InstalloProject? Project { get; init; }

    /// <summary>Target folder; default <c>outputs</c> next to the MSI.</summary>
    public string? Folder { get; init; }

    /// <summary>Also write the SBOM (on top of what the project asks for).</summary>
    public bool Sbom { get; init; }

    /// <summary>Also write the PSADT template.</summary>
    public bool Psadt { get; init; }

    /// <summary>Also write the answer file.</summary>
    public bool Answers { get; init; }

    /// <summary>Also write the deployment guide as PDF.</summary>
    public bool GuidePdf { get; init; }

    /// <summary>Also write an MSIX package with default settings when the project has none.</summary>
    public bool Msix { get; init; }

    /// <summary>Signing options for the MSIX, or null.</summary>
    public SigningOptions? Signing { get; init; }
}

/// <summary>Outcome of <see cref="OutputsOperation.Run"/>.</summary>
/// <param name="Folder">The folder the files were written to.</param>
/// <param name="Result">Files and diagnostics.</param>
public sealed record OutputsOutcome(string Folder, OutputsResult Result);

/// <summary>Writes the deployment outputs for an existing MSI. Shared by <c>installo outputs</c> and the server method <c>installo/outputs</c>.</summary>
public static class OutputsOperation
{
    /// <summary>Writes Intune, winget and the deployment guide always, and the other outputs when the project or the request asks for them.</summary>
    public static OutputsOutcome Run(OutputsRequest request)
    {
        var msi = Path.GetFullPath(request.MsiPath);
        var project = request.Project ?? FromMsi(MsiInfo.Read(msi));
        var spec = project.Outputs;
        var folder = Path.GetFullPath(request.Folder ?? Path.Combine(Path.GetDirectoryName(msi)!, "outputs"));
        var result = OutputsWriter.Write(project, msi, folder, spec with
        {
            Intune = true,
            Winget = true,
            Guide = true,
            Sbom = spec.Sbom || request.Sbom,
            Psadt = spec.Psadt || request.Psadt,
            Answers = spec.Answers || request.Answers,
            GuidePdf = spec.GuidePdf || request.GuidePdf,
            Msix = spec.Msix ?? (request.Msix ? new MsixSpec() : null),
        }, request.Signing);
        return new OutputsOutcome(folder, result);
    }

    /// <summary>Builds a minimal project from the facts stored in an MSI, for outputs without a YAML file.</summary>
    public static InstalloProject FromMsi(MsiInfo info)
    {
        var version = MsiVersion.TryParse(info.ProductVersion, out var v, out _) ? v : new MsiVersion(0, 0, 0);
        var upgrade = Guid.TryParse(info.UpgradeCode, out var g) ? g : Guid.Empty;
        var platform = info.Platform.ToLowerInvariant() switch
        {
            "x86" or "intel" => Platform.X86,
            "arm64" => Platform.Arm64,
            _ => Platform.X64,
        };
        var scope = info.AllUsers switch
        {
            "1" => InstallScope.PerMachine,
            "2" => InstallScope.Dual,
            _ => InstallScope.PerUser,
        };
        return new InstalloProject(
            InstalloProject.CurrentSchemaVersion,
            new ProductInfo(info.ProductName, info.Manufacturer, version, upgrade),
            platform,
            scope,
            InstalloProject.DefaultInstallDir,
            [],
            [],
            [],
            [],
            [],
            [new FeatureSpec(FeatureSpec.ImplicitId, info.ProductName, null, true, false)],
            new UpgradeSpec(),
            new Dictionary<string, string>(),
            Path.GetDirectoryName(info.Path) ?? ".");
    }
}
