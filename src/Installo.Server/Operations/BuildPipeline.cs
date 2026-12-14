using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Lint;
using Installo.Core.Model;
using Installo.Core.Parsing;
using Installo.Core.Signing;
using Installo.Core.Validation;

namespace Installo.Server.Operations;

/// <summary>Input of <see cref="BuildPipeline"/>.</summary>
/// <param name="YamlPath">Full path of the YAML file (used for relative paths and as the diagnostics file name).</param>
/// <param name="Text">The YAML text to build, which may differ from the file on disk when the editor has unsaved changes.</param>
/// <param name="Output">Output MSI path, or null for <c>out/&lt;name&gt;-&lt;version&gt;-&lt;platform&gt;.msi</c> next to the YAML file.</param>
/// <param name="Intermediate">Scratch folder, or null for <c>obj/installo</c> next to the YAML file.</param>
/// <param name="NoValidate">Skip ICE validation.</param>
/// <param name="NoSign">Do not sign even when the project has a signing section.</param>
/// <param name="NoOutputs">Do not write deployment outputs.</param>
/// <param name="WarnAsError">Treat warnings as errors.</param>
/// <param name="Baseline">Previous MSI for the Upgrade Guard, or null to use <c>upgrade.baseline</c>.</param>
internal sealed record BuildRequest(
    string YamlPath,
    string Text,
    string? Output,
    string? Intermediate,
    bool NoValidate,
    bool NoSign,
    bool NoOutputs,
    bool WarnAsError,
    string? Baseline);

/// <summary>Result of <see cref="BuildPipeline"/>.</summary>
/// <param name="Success">True when an MSI was produced without errors.</param>
/// <param name="MsiPath">The MSI, when produced.</param>
/// <param name="Diagnostics">Everything found.</param>
/// <param name="UpgradeReportPath">The Upgrade Guard markdown report, when a baseline was compared.</param>
/// <param name="Outputs">Deployment output files that were written.</param>
internal sealed record BuildOutcome(
    bool Success,
    string? MsiPath,
    IReadOnlyList<Diagnostic> Diagnostics,
    string? UpgradeReportPath,
    IReadOnlyList<string> Outputs);

/// <summary>
/// The pipeline of <c>installo build</c>: parse, signing options, sign or scan binaries, build, ICE, Upgrade Guard,
/// sign the MSI, outputs. It stops at the first step that produced errors.
/// </summary>
internal static class BuildPipeline
{
    /// <summary>Number of steps reported through the progress callback.</summary>
    public const int TotalSteps = 8;

    /// <summary>Runs the pipeline. Cancellation is checked between steps; a step that is running is not interrupted.</summary>
    public static BuildOutcome Run(BuildRequest request, ServerHooks hooks, Action<int, string> progress, CancellationToken cancellationToken)
    {
        var all = new List<Diagnostic>();
        string? reportPath = null;
        IReadOnlyList<string> outputs = [];

        BuildOutcome Finish(string? msi) =>
            new(msi is not null && !HasErrors(all, request.WarnAsError), msi, all, reportPath, outputs);

        progress(1, "Parsing " + Path.GetFileName(request.YamlPath));
        var parse = ProjectParser.Parse(request.Text, request.YamlPath);
        all.AddRange(parse.Diagnostics);
        if (parse.HasErrors || parse.Project is not { } project)
        {
            return Finish(null);
        }

        var yamlDir = Path.GetDirectoryName(request.YamlPath)!;
        var msi = Path.GetFullPath(request.Output ?? DefaultMsiPath(project, yamlDir));
        var intermediate = Path.GetFullPath(request.Intermediate ?? Path.Combine(yamlDir, "obj", "installo"));

        cancellationToken.ThrowIfCancellationRequested();
        SigningOptions? signing = null;
        if (!request.NoSign && hooks.MapSigning is { } map)
        {
            var (options, error) = map(project.Signing, yamlDir);
            signing = options;
            if (error is not null)
            {
                all.Add(error);
                progress(2, "Signing: invalid settings");
                return Finish(null);
            }
        }

        progress(2, signing is null ? "Signing: off" : "Signing: " + signing.Provider);

        cancellationToken.ThrowIfCancellationRequested();
        var sources = MsiBuilder.ResolveSourceFiles(project, out _);
        if (signing is not null && project.Signing!.SignFiles)
        {
            progress(3, $"Signing {sources.Count} source file candidates");
            all.AddRange(SigningPipeline.SignBeforePackaging(sources, signing));
        }
        else
        {
            progress(3, "Checking binaries for signatures");
            all.AddRange(UnsignedBinaryScanner.Scan(sources));
        }

        if (HasErrors(all, false))
        {
            return Finish(null);
        }

        cancellationToken.ThrowIfCancellationRequested();
        progress(4, "Building " + Path.GetFileName(msi));
        var built = MsiBuilder.Build(project, new BuildOptions(msi, intermediate));
        all.AddRange(built.Diagnostics);
        if (!built.Success || HasErrors(all, false))
        {
            return Finish(null);
        }

        msi = built.OutputPath ?? msi;

        cancellationToken.ThrowIfCancellationRequested();
        if (request.NoValidate)
        {
            progress(5, "ICE validation: skipped");
        }
        else
        {
            progress(5, "Validating (ICE)");
            all.AddRange(IceValidator.Validate(msi));
            if (HasErrors(all, false))
            {
                return Finish(null);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var baseline = request.Baseline is { Length: > 0 } given
            ? Path.GetFullPath(given)
            : project.Upgrade.Baseline is { Length: > 0 } rel ? Path.GetFullPath(Path.Combine(yamlDir, rel)) : null;
        if (baseline is null)
        {
            progress(6, "Upgrade Guard: no baseline");
        }
        else
        {
            progress(6, "Upgrade Guard against " + Path.GetFileName(baseline));
            if (!File.Exists(baseline))
            {
                all.Add(new Diagnostic("INS4099", Severity.Error, $"The baseline MSI was not found: '{baseline}'."));
            }
            else
            {
                var guard = UpgradeGuard.Compare(baseline, msi);
                all.AddRange(guard);
                reportPath = msi + ".upgrade-report.md";
                File.WriteAllText(reportPath, UpgradeReport.ToMarkdown(baseline, msi, guard));
            }

            if (HasErrors(all, false))
            {
                return Finish(null);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (signing is null)
        {
            progress(7, "Signing the MSI: skipped");
        }
        else
        {
            progress(7, "Signing the MSI");
            all.AddRange(SigningPipeline.SignPackage(msi, signing));
            if (HasErrors(all, false))
            {
                return Finish(null);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (request.NoOutputs || hooks.WriteOutputs is not { } write)
        {
            progress(8, "Outputs: skipped");
        }
        else
        {
            progress(8, "Writing outputs");
            var folder = Path.Combine(Path.GetDirectoryName(msi)!, "outputs");
            var result = write(project, msi, folder, project.Outputs);
            all.AddRange(result.Diagnostics);
            outputs = result.Files.ToList();
        }

        return Finish(msi);
    }

    /// <summary>Default MSI path: <c>out/&lt;name&gt;-&lt;version&gt;-&lt;platform&gt;.msi</c> next to the YAML file.</summary>
    public static string DefaultMsiPath(InstalloProject project, string yamlDir) =>
        Path.Combine(
            yamlDir,
            "out",
            SafeFileName($"{project.Product.Name}-{project.Product.Version}-{project.Platform.ToString().ToLowerInvariant()}.msi"));

    private static bool HasErrors(IEnumerable<Diagnostic> diagnostics, bool warningsAreErrors) =>
        diagnostics.Any(d => d.Severity == Severity.Error || (warningsAreErrors && d.Severity == Severity.Warning));

    private static string SafeFileName(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
}
