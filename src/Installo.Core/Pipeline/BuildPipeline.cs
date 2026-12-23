﻿using Installo.Core.Build;
using Installo.Core.Bundle;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Lint;
using Installo.Core.Model;
using Installo.Core.Parsing;
using Installo.Core.Signing;
using Installo.Core.Validation;

namespace Installo.Core.Pipeline;

/// <summary>Signing settings that a caller (for example MSBuild properties) layers on top of the YAML <c>signing:</c> section.</summary>
public sealed record SigningOverrides
{
    /// <summary>Provider name: certificateStore, pfxFile, azureArtifactSigning or command.</summary>
    public string? Provider { get; init; }

    /// <summary>Certificate thumbprint (certificateStore).</summary>
    public string? Thumbprint { get; init; }

    /// <summary>PFX path (pfxFile).</summary>
    public string? PfxFile { get; init; }

    /// <summary>Name of the environment variable that holds the PFX password. The password itself is never accepted.</summary>
    public string? PfxPasswordEnvVar { get; init; }

    /// <summary>RFC 3161 timestamp server.</summary>
    public string? TimestampUrl { get; init; }

    /// <summary>True when nothing is overridden.</summary>
    public bool IsEmpty => Provider is null && Thumbprint is null && PfxFile is null && PfxPasswordEnvVar is null && TimestampUrl is null;
}

/// <summary>Everything the build pipeline needs. Defaults match <c>installo build</c>.</summary>
/// <param name="YamlPath">Full path of the YAML file.</param>
public sealed record BuildPipelineOptions(string YamlPath)
{
    /// <summary>MSI path; default <c>out\&lt;name&gt;-&lt;version&gt;-&lt;platform&gt;.msi</c> next to the YAML file.</summary>
    public string? OutputPath { get; init; }

    /// <summary>Folder for the MSI when <see cref="OutputPath"/> is not given; the file name is <c>name-version-platform.msi</c>.</summary>
    public string? OutputDirectory { get; init; }

    /// <summary>Intermediate folder; default <c>obj\installo</c> next to the YAML file.</summary>
    public string? IntermediateDirectory { get; init; }

    /// <summary>Run ICE validation.</summary>
    public bool Validate { get; init; } = true;

    /// <summary>Treat every warning as an error.</summary>
    public bool WarningsAsErrors { get; init; }

    /// <summary>Treat warnings with these codes as errors.</summary>
    public IReadOnlyCollection<string> WarningsAsErrorCodes { get; init; } = [];

    /// <summary>Sign when the YAML or <see cref="SigningOverrides"/> ask for it.</summary>
    public bool Sign { get; init; } = true;

    /// <summary>Signing settings that win over the YAML section.</summary>
    public SigningOverrides? SigningOverrides { get; init; }

    /// <summary>Write the Intune, winget and guide outputs.</summary>
    public bool WriteOutputs { get; init; } = true;

    /// <summary>Previous MSI for the Upgrade Guard. Overrides <c>upgrade.baseline</c>.</summary>
    public string? BaselinePath { get; init; }

    /// <summary>
    /// Folder that file set sources resolve against first (for example the publish folder). A relative source that does not exist
    /// there falls back to the YAML folder. Absolute sources are never changed.
    /// </summary>
    public string? SourceRoot { get; init; }

    /// <summary>Product version that always wins over the YAML (for example the MSBuild <c>InstalloVersion</c>).</summary>
    public string? VersionOverride { get; init; }

    /// <summary>Product version used when the YAML says <c>from-assembly</c> (for example the MSBuild project <c>Version</c>).</summary>
    public string? DefaultVersion { get; init; }

    /// <summary>YAML text to build instead of the file on disk (an editor with unsaved changes). Paths still resolve against <see cref="YamlPath"/>.</summary>
    public string? Text { get; init; }

    /// <summary>Build profile (a name under <c>profiles</c> in the YAML) whose variable values apply.</summary>
    public string? Profile { get; init; }

    /// <summary>Variable values that win over the profile and the YAML <c>variables</c> (<c>--var name=value</c>).</summary>
    public IReadOnlyDictionary<string, string>? Variables { get; init; }

    /// <summary>
    /// Cancels the build: harvesting, hashing and cabinet compression stop at once, ICE and signing finish their current call first.
    /// <see cref="BuildPipeline.Run"/> then throws <see cref="OperationCanceledException"/> and deletes the files this run wrote.
    /// </summary>
    public CancellationToken CancellationToken { get; init; }

    /// <summary>Receives one calm progress line per step.</summary>
    public Action<string>? Progress { get; init; }

    /// <summary>Formats a path for progress lines (the CLI shows paths relative to the current folder).</summary>
    public Func<string, string>? DisplayPath { get; init; }
}

/// <summary>Outcome of <see cref="BuildPipeline.Run"/>.</summary>
/// <param name="Succeeded">True when the MSI was built and no diagnostic counts as an error.</param>
/// <param name="MsiPath">The MSI, or null when the build stopped before it existed.</param>
/// <param name="BundlePath">The setup.exe bundle, when the project has prerequisites.</param>
/// <param name="OutputFiles">Bundle (first) and deployment output files written.</param>
/// <param name="Diagnostics">Everything found, in order.</param>
/// <param name="NotImplementedMessage">Set when a build step is not implemented yet.</param>
/// <param name="UpgradeReportPath">The Upgrade Guard markdown report, when a baseline was compared.</param>
public sealed record BuildPipelineResult(
    bool Succeeded,
    string? MsiPath,
    string? BundlePath,
    IReadOnlyList<string> OutputFiles,
    IReadOnlyList<Diagnostic> Diagnostics,
    string? NotImplementedMessage = null,
    string? UpgradeReportPath = null);

/// <summary>
/// The full build pipeline shared by the CLI and MSBuild: parse, signing options, sign or scan binaries, build the MSI,
/// ICE, Upgrade Guard, sign the MSI, bundle, outputs. It stops at the first step that produced errors.
/// </summary>
public static class BuildPipeline
{
    /// <summary>Default MSI path: <c>out/&lt;name&gt;-&lt;version&gt;-&lt;platform&gt;.msi</c> next to the YAML file.</summary>
    /// <param name="project">The project.</param>
    /// <param name="yamlDir">Folder of the YAML file.</param>
    /// <returns>The path.</returns>
    public static string DefaultMsiPath(InstalloProject project, string yamlDir)
    {
        // A version "from the program" is read from the files; the 0.0.0 placeholder is never used in a name.
        var version = ProductVersionResolver.Apply(project, _ => { })?.Product.Version.ToString() ?? "unknown-version";
        return Path.Combine(
            yamlDir,
            "out",
            SafeFileName($"{project.Product.Name}-{version}-{project.Platform.ToString().ToLowerInvariant()}{(project.Module is null ? ".msi" : ".msm")}"));
    }

    /// <summary>Replaces characters that are not valid in file names with an underscore.</summary>
    /// <param name="name">Proposed file name.</param>
    /// <returns>A valid file name.</returns>
    public static string SafeFileName(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    /// <summary>True when any diagnostic is an error, or a warning that the caller treats as an error.</summary>
    /// <param name="diagnostics">The diagnostics.</param>
    /// <param name="warningsAreErrors">Whether every warning counts.</param>
    /// <param name="errorCodes">Warning codes that count.</param>
    /// <returns>Whether the build failed.</returns>
    public static bool HasErrors(IEnumerable<Diagnostic> diagnostics, bool warningsAreErrors, IReadOnlyCollection<string>? errorCodes = null) =>
        diagnostics.Any(d => d.Severity == Severity.Error
            || (d.Severity == Severity.Warning && (warningsAreErrors || errorCodes?.Contains(d.Code, StringComparer.OrdinalIgnoreCase) == true)));

    /// <summary>Runs the pipeline. User mistakes become diagnostics; only unexpected failures throw.</summary>
    /// <param name="options">What to build and how.</param>
    /// <returns>The result.</returns>
    public static BuildPipelineResult Run(BuildPipelineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        List<string> produced = [];
        try
        {
            return RunSteps(options, produced);
        }
        catch (OperationCanceledException)
        {
            // A cancelled build must not leave an unvalidated or unsigned package that looks finished.
            foreach (var file in produced)
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Keep the cancellation as the outcome.
                }
            }

            throw;
        }
    }

    // Every file written to the output folder is added to <paramref name="produced"/>, so that a cancel can remove it.
    private static BuildPipelineResult RunSteps(BuildPipelineOptions options, List<string> produced)
    {
        var yaml = Path.GetFullPath(options.YamlPath);
        var show = options.DisplayPath ?? (p => p);
        void Progress(string line)
        {
            options.CancellationToken.ThrowIfCancellationRequested();
            options.Progress?.Invoke(line);
        }
        var all = new List<Diagnostic>();
        string? report = null;
        var warnCodes = options.WarningsAsErrorCodes;

        BuildPipelineResult Finish(string? msi, string? bundle = null, List<string>? written = null)
        {
            var failed = msi is null || HasErrors(all, options.WarningsAsErrors, warnCodes);
            return new BuildPipelineResult(!failed, msi, bundle, written ?? [], all, UpgradeReportPath: report);
        }

        // 1. Parse.
        Progress($"[1/8] Parsing {show(yaml)}");
        var parseOptions = new ParseOptions { Profile = options.Profile, Variables = options.Variables };
        var parse = options.Text is null ? ProjectLoader.LoadFile(yaml, parseOptions) : ProjectLoader.LoadText(options.Text, yaml, parseOptions);
        all.AddRange(parse.Diagnostics);
        if (parse.HasErrors || parse.Project is not { } parsed)
            return Finish(null);

        var yamlDir = Path.GetDirectoryName(yaml)!;
        var project = ApplyVersion(parsed, options, all, yaml);
        if (project is null)
            return Finish(null);
        if (!string.IsNullOrWhiteSpace(options.SourceRoot))
            project = RebaseSources(project, Path.GetFullPath(options.SourceRoot));

        // A version "from the program" is read once here, before anything is named, so the file name, ProductVersion, upgrade
        // ranges, updater, bundle and outputs all use the same value. It is never 0.0.0.
        var resolved = ProductVersionResolver.Apply(project, all.Add);
        if (resolved is null)
            return Finish(null);
        project = resolved;

        var msi = Path.GetFullPath(options.OutputPath
            ?? (options.OutputDirectory is { Length: > 0 } outDir ? Path.Combine(outDir, Path.GetFileName(DefaultMsiPath(project, yamlDir))) : DefaultMsiPath(project, yamlDir)));
        var intermediate = Path.GetFullPath(options.IntermediateDirectory ?? Path.Combine(yamlDir, "obj", "installo"));

        // 2. Signing options.
        var (signing, signingError) = options.Sign ? SigningMapper.Map(project.Signing, yamlDir) : (null, null);
        if (signingError is null && options.Sign && options.SigningOverrides is { IsEmpty: false } overrides)
            (signing, signingError) = ApplySigningOverrides(signing, overrides);
        Progress(signing is null ? "[2/8] Signing: off" : $"[2/8] Signing: {signing.Provider}");
        if (signingError is not null)
        {
            all.Add(signingError);
            return Finish(null);
        }

        // 3. Sign binaries before packaging, or warn about unsigned ones.
        var sources = MsiBuilder.ResolveSourceFiles(project, out _, options.CancellationToken);
        if (signing is not null && (project.Signing?.SignFiles ?? true))
        {
            Progress($"[3/8] Signing {sources.Count} source file candidates");
            all.AddRange(SigningPipeline.SignBeforePackaging(sources, signing));
        }
        else
        {
            Progress("[3/8] Checking binaries for signatures");
            all.AddRange(UnsignedBinaryScanner.Scan(sources));
        }

        if (HasErrors(all, false))
            return Finish(null);

        // 4. Build. The baseline (if any) also fixes the File.Sequence numbers of existing files.
        var baseline = options.BaselinePath is { } given
            ? Path.GetFullPath(given)
            : project.Upgrade.Baseline is { Length: > 0 } rel ? Path.GetFullPath(Path.Combine(yamlDir, rel)) : null;
        Progress($"[4/8] Building {show(msi)}");
        try
        {
            var result = MsiBuilder.Build(project, new BuildOptions(msi, intermediate)
            {
                BaselineMsi = baseline is not null && File.Exists(baseline) ? baseline : null,
                CancellationToken = options.CancellationToken,
            });
            all.AddRange(result.Diagnostics);
            if (!result.Success || HasErrors(all, false))
                return Finish(null);
            msi = result.OutputPath ?? msi;
            produced.Add(msi);
        }
        catch (NotImplementedException ex)
        {
            return new BuildPipelineResult(false, null, null, [], all, ex.Message);
        }

        // 5. ICE validation.
        if (!options.Validate)
            Progress("[5/8] ICE validation: skipped");
        else if (project.Module is not null)
        {
            // A merge module is checked with the merge module rules (mergemod.cub), not the package rules.
            Progress("[5/8] Validating the merge module (mergemod.cub)");
            try
            {
                all.AddRange(IceValidator.ValidateMergeModule(msi));
            }
            catch (FileNotFoundException ex)
            {
                all.Add(IceSkipped(ex));
            }

            if (HasErrors(all, false))
                return Finish(null);
        }
        else
        {
            Progress("[5/8] Validating (ICE)");
            IReadOnlyList<Diagnostic> ice = [];
            try
            {
                ice = IceValidator.CollapsePerUserIce91(IceValidator.Validate(msi), project.Scope == InstallScope.PerUser);
            }
            catch (FileNotFoundException ex)
            {
                all.Add(IceSkipped(ex));
            }

            // upgrade.replace: changed sets REINSTALLMODE on purpose (see PackagePlanner.Upgrade), so ICE40 about it is noise.
            all.AddRange(project.Upgrade.Replace == UpgradeReplace.Changed
                ? ice.Where(d => !(d.Code == "ICE40" && d.Message.Contains("REINSTALLMODE", StringComparison.Ordinal)))
                : ice);
            if (HasErrors(all, false))
                return Finish(null);
        }

        // 6. Upgrade Guard.
        if (baseline is null || project.Module is not null)
            Progress("[6/8] Upgrade Guard: no baseline");
        else
        {
            Progress($"[6/8] Upgrade Guard against {show(baseline)}");
            if (!File.Exists(baseline))
                all.Add(new Diagnostic(UpgradeCodes.Unreadable, Severity.Error, $"The baseline MSI was not found: '{baseline}'."));
            else
            {
                var guard = UpgradeGuard.Compare(baseline, msi, minorUpgrade: project.Product.ProductCode is not null);
                all.AddRange(guard);
                report = msi + ".upgrade-report.md";
                produced.Add(report);
                File.WriteAllText(report, UpgradeReport.ToMarkdown(baseline, msi, guard));
            }

            if (HasErrors(all, false))
                return Finish(null);
        }

        // 7. Sign the MSI.
        if (signing is null)
            Progress("[7/8] Signing the MSI: skipped");
        else
        {
            Progress("[7/8] Signing the MSI");
            all.AddRange(SigningPipeline.SignPackage(msi, signing));
            if (HasErrors(all, false))
                return Finish(null);
        }

        // Bundle (setup.exe): after the MSI is signed (it embeds the signed MSI), and it is signed last.
        string? bundle = null;
        project = Build.CustomActions.ManagedRuntimeRequirement.Apply(project, all);
        // Only on request (bundle.enabled): by default a build produces the MSI alone.
        var wantsBundle = project.Prerequisites.Count > 0 || project.Bundle.Chain.Count > 0;
        if (wantsBundle && !project.Bundle.Enabled)
            Progress("      No setup.exe: set bundle.enabled to true to build one that installs the prerequisites");
        if (wantsBundle && project.Bundle.Enabled)
        {
            Progress("      Building the setup.exe bundle");
            bundle = BuildBundle(project, msi, signing, all);
            if (bundle is not null)
                produced.Add(bundle);
            if (bundle is null || HasErrors(all, false))
                return Finish(null);
        }

        // Transforms and the patch are built from the signed MSI.
        List<string> written = bundle is null ? [] : [bundle];
        bool adminOk;
        try
        {
            adminOk = AdminOutputs.Write(project, msi, options.Validate, Progress, all, written);
        }
        finally
        {
            produced.AddRange(written);
        }

        if (!adminOk || HasErrors(all, false))
            return Finish(null);

        // 8. Outputs, after signing.
        if (!options.WriteOutputs || project.Module is not null)
            Progress("[8/8] Outputs: skipped");
        else
        {
            Progress("[8/8] Writing outputs");
            var folder = Path.Combine(Path.GetDirectoryName(msi)!, "outputs");
            var outputs = OutputsWriter.Write(project, msi, folder, project.Outputs, signing);
            all.AddRange(outputs.Diagnostics);
            written.AddRange(outputs.Files);
        }

        return Finish(msi, bundle, written);
    }

    private static Diagnostic IceSkipped(FileNotFoundException ex) =>
        new(PipelineCodes.IceSkipped, Severity.Warning, "ICE validation was skipped, so the package was built but not validated: " + ex.Message);

    // Builds the bundle next to the MSI and signs it (the payload is appended first, then Authenticode signs the whole file).
    private static string? BuildBundle(InstalloProject project, string msi, SigningOptions? signing, List<Diagnostic> all)
    {
        var stub = BootstrapperLocator.Find(project.Platform.ToString());
        if (stub is null)
        {
            all.Add(new Diagnostic(BundleCodes.BootstrapperMissing, Severity.Error,
                $"The bootstrapper (InstalloSetup.exe, {project.Platform.ToString().ToLowerInvariant()}) was not found. Run src/Native/Bootstrapper/build-native.ps1 or set {BootstrapperLocator.DirectoryVariable}."));
            return null;
        }

        var output = Path.Combine(Path.GetDirectoryName(msi)!, BundleBuilder.DefaultFileName(project));
        var result = BundleBuilder.Build(project, msi, output, new BundleOptions(stub.FullName, project.Bundle.Offline, Accent: project.Bundle.Accent ?? project.Ui.Accent));
        all.AddRange(result.Diagnostics);
        if (!result.Success || result.OutputPath is null)
            return null;

        if (signing is not null)
            all.AddRange(SigningPipeline.SignPackage(result.OutputPath, signing));

        return result.OutputPath;
    }

    // Version precedence: explicit override, then an explicit YAML version, then the default (only when the YAML says from-assembly).
    private static InstalloProject? ApplyVersion(InstalloProject project, BuildPipelineOptions options, List<Diagnostic> all, string yaml)
    {
        string? text = null;
        if (!string.IsNullOrWhiteSpace(options.VersionOverride))
            text = options.VersionOverride;
        else if (project.Product.VersionFromAssembly && !string.IsNullOrWhiteSpace(options.DefaultVersion))
            text = options.DefaultVersion;
        if (text is null)
            return project;

        if (!TryParseVersion(text, out var version, out var error))
        {
            all.Add(new Diagnostic(PipelineCodes.InvalidVersionOverride, Severity.Error,
                $"The version '{text}' cannot be used as a product version: {error}", new SourceLocation(yaml, 1, 1)));
            return null;
        }

        if (version.RevisionWarning is { } warning)
            all.Add(new Diagnostic(ParseCodes.RevisionIgnored, Severity.Warning, warning, new SourceLocation(yaml, 1, 1)));
        return project with { Product = project.Product with { Version = version, VersionFromAssembly = false } };
    }

    // Accepts SemVer-like input such as 1.2.3-beta.4+abc by dropping the pre-release and build metadata.
    private static bool TryParseVersion(string text, out MsiVersion version, out string? error)
    {
        var cut = text.Trim();
        var suffix = cut.IndexOfAny(['-', '+']);
        if (suffix > 0)
            cut = cut[..suffix];
        if (cut.Count(c => c == '.') == 1)
            cut += ".0";
        return MsiVersion.TryParse(cut, out version, out error);
    }

    // Relative file set sources resolve against the source root first; when nothing is there they stay relative to the YAML file.
    private static InstalloProject RebaseSources(InstalloProject project, string root)
    {
        var files = project.Files.Select(set => set with { Source = Rebase(set.Source, root, project.ProjectDirectory) }).ToList();
        return project with { Files = files };
    }

    private static string Rebase(string source, string root, string yamlDir)
    {
        var trimmed = source.Trim();
        if (Path.IsPathRooted(trimmed))
            return source;

        var wild = trimmed.IndexOfAny(['*', '?']);
        var literal = wild < 0 ? trimmed : trimmed[..wild];
        var slash = literal.LastIndexOfAny(['/', '\\']);
        var probe = wild < 0 ? trimmed : slash < 0 ? "" : literal[..slash];
        var underRoot = Path.GetFullPath(Path.Combine(root, probe.Replace('/', '\\')));
        var found = probe.Length == 0 ? Directory.Exists(root) : File.Exists(underRoot) || Directory.Exists(underRoot);
        return found ? Path.Combine(root, trimmed.Replace('/', '\\')) : source;
    }

    // Layers MSBuild style overrides on the YAML options. Only the name of the password variable is ever accepted.
    private static (SigningOptions?, Diagnostic?) ApplySigningOverrides(SigningOptions? current, SigningOverrides overrides)
    {
        var options = current ?? new SigningOptions();
        if (overrides.Provider is { Length: > 0 } name)
        {
            var provider = name.Trim().ToLowerInvariant() switch
            {
                "certificatestore" => SigningProvider.CertificateStore,
                "pfxfile" => SigningProvider.PfxFile,
                "azureartifactsigning" => SigningProvider.AzureArtifactSigning,
                "command" => SigningProvider.Command,
                _ => SigningProvider.None,
            };
            if (provider == SigningProvider.None)
            {
                return (null, new Diagnostic(SigningCodes.InvalidOptions, Severity.Error,
                    $"Unknown signing provider '{name}'. Use certificateStore, pfxFile, azureArtifactSigning or command."));
            }

            options = options with { Provider = provider };
        }

        if (overrides.Thumbprint is { Length: > 0 } thumbprint)
            options = options with { Thumbprint = thumbprint };
        if (overrides.PfxFile is { Length: > 0 } pfx)
            options = options with { PfxPath = Path.GetFullPath(pfx) };
        if (overrides.PfxPasswordEnvVar is { Length: > 0 } env)
            options = options with { PfxPasswordEnvVar = env };
        if (overrides.TimestampUrl is { Length: > 0 } url)
            options = options with { TimestampUrl = url };
        return (options.Provider == SigningProvider.None ? null : options, null);
    }
}
