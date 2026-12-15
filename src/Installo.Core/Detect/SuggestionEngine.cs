namespace Installo.Core.Detect;

/// <summary>
/// Looks at a publish folder and, when known, the .NET project, and suggests what the YAML probably needs: prerequisites, a service,
/// firewall and URL reservations for web apps, a license, the main executable and icon, config edits and signing. It reads files only:
/// nothing is run, and no signature is verified (a missing certificate table is enough to call a binary unsigned).
/// </summary>
public static class SuggestionEngine
{
    private static readonly Func<DetectContext, IEnumerable<Suggestion>>[] Detectors =
    [
        PrerequisiteDetector.Detect,
        ServiceDetector.Detect,
        WebAppDetector.Detect,
        LicenseDetector.Detect,
        MainExecutableDetector.Detect,
        ConfigFileDetector.Detect,
        SigningDetector.Detect,
        FilesDetector.Detect,
    ];

    /// <summary>Detects suggestions. A missing publish folder gives only what the project and its folder can tell.</summary>
    /// <param name="publishDir">The publish folder (the output of <c>dotnet publish</c>).</param>
    /// <param name="projectPath">The <c>.sln</c>, <c>.slnx</c> or project file, or null.</param>
    /// <param name="yamlDirectory">Folder of the installo.yaml. When given, paths in the snippets are relative to it; otherwise to the project folder, or the publish folder.</param>
    /// <returns>The suggestions, most confident first, otherwise in a fixed order.</returns>
    public static IReadOnlyList<Suggestion> Suggest(string publishDir, string? projectPath = null, string? yamlDirectory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publishDir);
        string? projectDir = null;
        InspectedProject? project = null;
        if (!string.IsNullOrWhiteSpace(projectPath))
        {
            var full = Path.GetFullPath(projectPath);
            var folder = Path.GetDirectoryName(full)!;
            var inspection = DotNetProjectInspector.Inspect(full, folder);
            if (inspection.Projects.Count > 0)
            {
                project = inspection.Projects[inspection.Main];
                projectDir = Path.GetDirectoryName(Path.GetFullPath(Path.Combine(folder, project.Path.Replace('/', Path.DirectorySeparatorChar))));
            }
        }

        var context = new DetectContext(publishDir, projectDir, project, yamlDirectory);
        var all = new List<Suggestion>();
        foreach (var detector in Detectors)
        {
            try
            {
                all.AddRange(detector(context));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                // One detector failing on an odd file must not hide what the others found.
            }
        }

        return all.Select((s, i) => (s, i)).OrderBy(x => SuggestionConfidence.Rank(x.s.Confidence)).ThenBy(x => x.i).Select(x => x.s).ToList();
    }
}
