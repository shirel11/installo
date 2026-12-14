using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Outputs;

namespace Installo.Cli;

/// <summary>Shared by <c>build</c> and <c>outputs</c>: writes the deployment outputs of a finished MSI.</summary>
internal static class OutputsRunner
{
    /// <summary>
    /// Writes the outputs enabled in <paramref name="spec"/> into <paramref name="folder"/>.
    /// When all three are enabled the <see cref="OutputsFacade"/> does it in one call.
    /// </summary>
    public static OutputsResult Write(InstalloProject project, string msi, string folder, OutputsSpec spec)
    {
        var winget = new WingetOptions(spec.WingetPackageId, spec.WingetInstallerUrl);
        if (spec is { Intune: true, Winget: true, Guide: true })
            return OutputsFacade.WriteAll(project, msi, folder, new OutputsOptions(winget));

        var info = MsiInfo.Read(msi);
        var files = new List<string>();
        var diagnostics = new List<Diagnostic>();
        Directory.CreateDirectory(folder);
        if (spec.Intune)
            files.Add(IntuneWinPackager.Create(msi, folder));
        if (spec.Winget)
        {
            var result = WingetManifestWriter.Write(info, winget with { ShortDescription = project.Product.Description }, Path.Combine(folder, "winget"));
            files.AddRange(result.Files);
            diagnostics.AddRange(result.Diagnostics);
        }

        if (spec.Guide)
        {
            var guide = Path.Combine(folder, Path.GetFileNameWithoutExtension(msi) + "-deployment-guide.md");
            DeploymentGuideWriter.Write(project, info, guide);
            files.Add(guide);
        }

        return new OutputsResult(files, diagnostics);
    }

    /// <summary>Builds a minimal project from the facts stored in an MSI, for <c>outputs</c> without a YAML file.</summary>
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
