using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Outputs;

namespace Installo.Core.Pipeline;

/// <summary>Writes the deployment outputs (Intune, winget, guide, PDF guide, SBOM, PSADT, answer file, ADMX) of a finished MSI. Shared by the CLI and MSBuild.</summary>
public static class OutputsWriter
{
    /// <summary>
    /// Writes the outputs enabled in <paramref name="spec"/> into <paramref name="folder"/>.
    /// When all three are enabled the <see cref="OutputsFacade"/> does it in one call.
    /// </summary>
    /// <param name="project">The project the MSI was built from.</param>
    /// <param name="msi">The finished (and signed) MSI.</param>
    /// <param name="folder">Target folder.</param>
    /// <param name="spec">Which outputs to write.</param>
    /// <returns>The files written and any diagnostics.</returns>
    public static OutputsResult Write(InstalloProject project, string msi, string folder, OutputsSpec spec)
    {
        var core = WriteCore(project, msi, folder, spec);
        if (!spec.Sbom && !spec.Psadt && !spec.Answers && !spec.GuidePdf && spec.Admx is null)
            return core;

        var diagnostics = core.Diagnostics.ToList();
        var timestamp = spec.Sbom ? SbomWriter.TimestampFromEnvironment(diagnostics) : null;
        var extra = ExtraOutputsWriter.Write(project, MsiInfo.Read(msi), folder, spec, timestamp);
        diagnostics.AddRange(extra.Diagnostics);
        return new OutputsResult(core.Files.Concat(extra.Files).ToList(), diagnostics);
    }

    private static OutputsResult WriteCore(InstalloProject project, string msi, string folder, OutputsSpec spec)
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
}
