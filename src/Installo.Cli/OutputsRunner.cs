using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Outputs;

namespace Installo.Cli;

/// <summary>Shared by <c>build</c> and <c>outputs</c>: writes the deployment outputs of a finished MSI.</summary>
internal static class OutputsRunner
{
    /// <summary>Writes the outputs enabled in <paramref name="spec"/> into <paramref name="folder"/> (see <see cref="Installo.Core.Pipeline.OutputsWriter"/>).</summary>
    public static OutputsResult Write(InstalloProject project, string msi, string folder, OutputsSpec spec, Installo.Core.Signing.SigningOptions? signing = null) =>
        Installo.Core.Pipeline.OutputsWriter.Write(project, msi, folder, spec, signing);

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
