using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Outputs.Pdf;

namespace Installo.Core.Outputs;

/// <summary>
/// Writes the IT deployment guide as a PDF, with the same content as the Markdown guide. The PDF uses the standard fonts, which cannot
/// show Hebrew or other non-Latin text; then no PDF is written and an info diagnostic says so (the Markdown guide is still written).
/// </summary>
public static class DeploymentGuidePdfWriter
{
    /// <summary>Writes the PDF to <paramref name="outputPath"/>, or nothing when the text cannot be shown.</summary>
    /// <returns>The written file (none when skipped) and the diagnostics.</returns>
    public static OutputsResult Write(InstalloProject project, MsiInfo info, string outputPath)
    {
        var markdown = DeploymentGuideWriter.Render(project, info);
        if (PdfText.FirstUnsupported(markdown) is { } c)
        {
            return new OutputsResult([], [new Diagnostic(ExtraOutputCodes.GuidePdfUnsupportedText, Severity.Info,
                $"The PDF deployment guide was not written: the text contains the character U+{(int)c:X4}, which the standard PDF fonts cannot show. The Markdown guide has the full text.")]);
        }

        var dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllBytes(outputPath, MarkdownPdfRenderer.Render(markdown, $"{info.ProductName} {info.ProductVersion} - IT deployment guide"));
        return new OutputsResult([outputPath], []);
    }
}
