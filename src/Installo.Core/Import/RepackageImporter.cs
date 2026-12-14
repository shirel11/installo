using System.Text;
using System.Text.Json;
using Installo.Core.Diagnostics;

namespace Installo.Core.Import;

/// <summary>Reads a capture from disk, converts it and writes the project folder. The Sandbox is not needed.</summary>
public static class RepackageImporter
{
    /// <summary>Reads <c>capture.json</c> and converts it.</summary>
    /// <param name="captureJson">Path of <c>capture.json</c>.</param>
    /// <param name="options">Output settings.</param>
    public static RepackageResult Import(string captureJson, RepackageOptions options)
    {
        ArgumentException.ThrowIfNullOrEmpty(captureJson);
        ArgumentNullException.ThrowIfNull(options);
        try
        {
            return RepackageConverter.Convert(RepackageCapture.Parse(File.ReadAllText(captureJson, Encoding.UTF8)), options);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            var diagnostic = new Diagnostic(ImportCodes.CaptureUnreadable, Severity.Error, $"The capture file '{captureJson}' could not be read: {ex.Message}");
            return new RepackageResult("", "", null, [], new Dictionary<string, string>(), [], [diagnostic]);
        }
    }

    /// <summary>
    /// Writes the YAML, the report, the task XML files and the copies of the captured files into <paramref name="outputDirectory"/>.
    /// Returns the diagnostics for files that could not be copied (empty when all went well).
    /// </summary>
    /// <param name="result">A successful conversion.</param>
    /// <param name="storeFolder">Folder that holds the stored copies of the captured files.</param>
    /// <param name="outputDirectory">Output folder; created when missing.</param>
    /// <param name="options">The options used for the conversion.</param>
    public static IReadOnlyList<Diagnostic> WriteOutput(RepackageResult result, string storeFolder, string outputDirectory, RepackageOptions options)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(options);
        var output = Path.GetFullPath(outputDirectory);
        var store = Path.GetFullPath(storeFolder);
        Directory.CreateDirectory(output);
        var utf8 = new UTF8Encoding(false);
        var problems = new List<Diagnostic>();
        foreach (var copy in result.Copies)
        {
            var source = Path.GetFullPath(Path.Combine(store, copy.StoredPath));
            var target = Path.GetFullPath(Path.Combine(output, copy.Destination));
            if (!target.StartsWith(output + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || !source.StartsWith(store + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                problems.Add(new Diagnostic(ImportCodes.CaptureUnreadable, Severity.Warning, $"Skipped '{copy.Destination}': the path leaves the folder."));
                continue;
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(source, target, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add(new Diagnostic(ImportCodes.CaptureUnreadable, Severity.Warning, $"Could not copy '{copy.Destination}': {ex.Message}"));
            }
        }

        foreach (var (destination, xml) in result.TaskFiles)
        {
            var target = Path.GetFullPath(Path.Combine(output, destination));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, xml, utf8);
        }

        File.WriteAllText(Path.Combine(output, options.YamlFileName), result.Yaml, utf8);
        File.WriteAllText(Path.Combine(output, "repackage-report.md"), result.Report, utf8);
        return problems;
    }
}
