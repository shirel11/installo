using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Outputs;

/// <summary>Options for <see cref="OutputsFacade.WriteAll"/>.</summary>
/// <param name="Winget">winget options; project description is used when no short description is set.</param>
public sealed record OutputsOptions(WingetOptions? Winget = null);

/// <summary>Files and diagnostics produced by <see cref="OutputsFacade.WriteAll"/>.</summary>
/// <param name="Files">Written files.</param>
/// <param name="Diagnostics">Diagnostics from all writers.</param>
public sealed record OutputsResult(IReadOnlyList<string> Files, IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>Writes every enterprise deployment output for a built MSI.</summary>
public static class OutputsFacade
{
    /// <summary>Writes the .intunewin, winget manifest and deployment guide into <paramref name="outputFolder"/>.</summary>
    public static OutputsResult WriteAll(InstalloProject project, string msiPath, string outputFolder, OutputsOptions? options = null)
    {
        var info = MsiInfo.Read(msiPath);
        var files = new List<string>();
        var diagnostics = new List<Diagnostic>();
        Directory.CreateDirectory(outputFolder);

        files.Add(IntuneWinPackager.Create(msiPath, outputFolder));

        var winget = options?.Winget ?? new WingetOptions();
        winget = winget with { ShortDescription = winget.ShortDescription ?? project.Product.Description };
        var wingetResult = WingetManifestWriter.Write(info, winget, Path.Combine(outputFolder, "winget"));
        files.AddRange(wingetResult.Files);
        diagnostics.AddRange(wingetResult.Diagnostics);

        var guide = Path.Combine(outputFolder, Path.GetFileNameWithoutExtension(msiPath) + "-deployment-guide.md");
        DeploymentGuideWriter.Write(project, info, guide);
        files.Add(guide);
        return new OutputsResult(files, diagnostics);
    }
}
