using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Outputs;

/// <summary>Writes the SBOM, PSADT template and answer file outputs (the ones enabled in <see cref="OutputsSpec"/>).</summary>
public static class ExtraOutputsWriter
{
    /// <summary>Folder name of the PSADT template below the outputs folder.</summary>
    public const string PsadtFolderName = "psadt";

    /// <summary>Folder name of the answer file below the outputs folder.</summary>
    public const string AnswersFolderName = "answers";

    /// <summary>Folder name of the Group Policy templates below the outputs folder.</summary>
    public const string AdmxFolderName = "admx";

    /// <summary>
    /// Writes the enabled extra outputs into <paramref name="folder"/>: the SBOM file(s) and the PDF guide next to the MSI outputs, the PSADT
    /// template in <c>psadt</c>, the answer file in <c>answers</c> and the ADMX/ADML templates in <c>admx</c>. Does nothing when none is enabled.
    /// </summary>
    /// <param name="project">The project the MSI was built from.</param>
    /// <param name="info">Facts of the finished MSI.</param>
    /// <param name="folder">Outputs folder.</param>
    /// <param name="spec">Which outputs to write.</param>
    /// <param name="timestamp">SBOM timestamp; null writes none (see <see cref="SbomWriter.TimestampFromEnvironment"/>).</param>
    public static OutputsResult Write(InstalloProject project, MsiInfo info, string folder, OutputsSpec spec, DateTimeOffset? timestamp = null)
    {
        var files = new List<string>();
        var diagnostics = new List<Diagnostic>();

        void Add(OutputsResult result)
        {
            files.AddRange(result.Files);
            diagnostics.AddRange(result.Diagnostics);
        }

        if (spec.Sbom)
            Add(SbomWriter.Write(project, info, folder, new SbomOptions(spec.SbomFormat, timestamp)));
        if (spec.Psadt)
            Add(PsadtTemplateWriter.Write(project, info, Path.Combine(folder, PsadtFolderName)));
        if (spec.Answers)
            Add(AnswerFileWriter.Write(project, info, Path.Combine(folder, AnswersFolderName)));
        if (spec.GuidePdf)
            Add(DeploymentGuidePdfWriter.Write(project, info, Path.Combine(folder, Path.GetFileNameWithoutExtension(info.Path) + "-deployment-guide.pdf")));
        if (spec.Admx is { } admx)
            Add(AdmxWriter.Write(project, admx, Path.Combine(folder, AdmxFolderName)));
        return new OutputsResult(files, diagnostics);
    }
}
