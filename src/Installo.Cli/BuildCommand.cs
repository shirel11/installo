using Installo.Core.Build;
using Installo.Core.Bundle;
using Installo.Core.Diagnostics;
using Installo.Core.Lint;
using Installo.Core.Model;
using Installo.Core.Parsing;
using Installo.Core.Signing;
using Installo.Core.Validation;

namespace Installo.Cli;

internal static partial class Commands
{
    /// <summary>
    /// The full build pipeline: parse, signing options, sign or scan binaries, build the MSI, ICE, Upgrade Guard,
    /// sign the MSI, outputs (after signing, so hashes match the signed file), summary.
    /// It stops at the first step that produced errors, after printing everything found so far.
    /// </summary>
    public static int Build(CommandContext ctx)
    {
        if (!TryResolveYaml(ctx, out var yaml))
            return 1;

        var warnAsError = ctx.Args.Has("warnaserror");
        var all = new List<Diagnostic>();

        int Finish(string? output, List<string>? written = null)
        {
            ctx.Print(all);
            var failed = output is null || HasErrors(all, warnAsError);
            if (!failed && written is { Count: > 0 })
            {
                foreach (var file in written)
                    ctx.Summary($"  output: {ctx.Printer.RelativePath(file)}");
            }

            ctx.Summary(failed
                ? ctx.Printer.Failure($"Build failed ({DiagnosticPrinter.Counts(all, warnAsError)})")
                : ctx.Printer.Success($"Build succeeded: {ctx.Printer.RelativePath(output!)} ({DiagnosticPrinter.Counts(all)})"));
            return failed ? 1 : 0;
        }

        // 1. Parse.
        ctx.Progress($"[1/8] Parsing {ctx.Printer.RelativePath(yaml)}");
        var parse = ProjectParser.ParseFile(yaml);
        all.AddRange(parse.Diagnostics);
        if (parse.HasErrors || parse.Project is not { } project)
            return Finish(null);

        var yamlDir = Path.GetDirectoryName(yaml)!;
        var msi = Path.GetFullPath(ctx.Args.Get("output") ?? DefaultMsiPath(project, yamlDir));
        var intermediate = Path.GetFullPath(ctx.Args.Get("intermediate") ?? Path.Combine(yamlDir, "obj", "installo"));

        // 2. Signing options.
        var (signing, signingError) = ctx.Args.Has("no-sign") ? (null, null) : SigningMapper.Map(project.Signing, yamlDir);
        ctx.Progress(signing is null ? "[2/8] Signing: off" : $"[2/8] Signing: {signing.Provider}");
        if (signingError is not null)
        {
            all.Add(signingError);
            return Finish(null);
        }

        // 3. Sign binaries before packaging, or warn about unsigned ones.
        var sources = MsiBuilder.ResolveSourceFiles(project, out _);
        if (signing is not null && project.Signing!.SignFiles)
        {
            ctx.Progress($"[3/8] Signing {sources.Count} source file candidates");
            all.AddRange(SigningPipeline.SignBeforePackaging(sources, signing));
        }
        else
        {
            ctx.Progress("[3/8] Checking binaries for signatures");
            all.AddRange(UnsignedBinaryScanner.Scan(sources));
        }

        if (HasErrors(all, false))
            return Finish(null);

        // 4. Build.
        ctx.Progress($"[4/8] Building {ctx.Printer.RelativePath(msi)}");
        try
        {
            var result = MsiBuilder.Build(project, new BuildOptions(msi, intermediate));
            all.AddRange(result.Diagnostics);
            if (!result.Success || HasErrors(all, false))
                return Finish(null);
            msi = result.OutputPath ?? msi;
        }
        catch (NotImplementedException ex)
        {
            ctx.Print(all);
            ctx.Err.WriteLine($"error: not implemented yet: {ex.Message}");
            return 1;
        }

        // 5. ICE validation.
        if (ctx.Args.Has("no-validate"))
            ctx.Progress("[5/8] ICE validation: skipped");
        else
        {
            ctx.Progress("[5/8] Validating (ICE)");
            all.AddRange(IceValidator.Validate(msi));
            if (HasErrors(all, false))
                return Finish(null);
        }

        // 6. Upgrade Guard.
        var baseline = ctx.Args.Get("baseline") is { } given
            ? Path.GetFullPath(given)
            : project.Upgrade.Baseline is { Length: > 0 } rel ? Path.GetFullPath(Path.Combine(yamlDir, rel)) : null;
        if (baseline is null)
            ctx.Progress("[6/8] Upgrade Guard: no baseline");
        else
        {
            ctx.Progress($"[6/8] Upgrade Guard against {ctx.Printer.RelativePath(baseline)}");
            if (!File.Exists(baseline))
                all.Add(new Diagnostic("INS4099", Severity.Error, $"The baseline MSI was not found: '{baseline}'."));
            else
            {
                var guard = UpgradeGuard.Compare(baseline, msi);
                all.AddRange(guard);
                File.WriteAllText(msi + ".upgrade-report.md", UpgradeReport.ToMarkdown(baseline, msi, guard));
            }

            if (HasErrors(all, false))
                return Finish(null);
        }

        // 7. Sign the MSI.
        if (signing is null)
            ctx.Progress("[7/8] Signing the MSI: skipped");
        else
        {
            ctx.Progress("[7/8] Signing the MSI");
            all.AddRange(SigningPipeline.SignPackage(msi, signing));
            if (HasErrors(all, false))
                return Finish(null);
        }

        // Bundle (setup.exe): after the MSI is signed (it embeds the signed MSI), and it is signed last.
        string? bundle = null;
        if (project.Prerequisites.Count > 0)
        {
            ctx.Progress("[7/8] Building the setup.exe bundle");
            bundle = BuildBundle(project, msi, signing, all);
            if (bundle is null || HasErrors(all, false))
                return Finish(null);
        }

        // 8. Outputs, after signing.
        List<string>? written = bundle is null ? null : [bundle];
        if (ctx.Args.Has("no-outputs"))
            ctx.Progress("[8/8] Outputs: skipped");
        else
        {
            ctx.Progress("[8/8] Writing outputs");
            var folder = Path.Combine(Path.GetDirectoryName(msi)!, "outputs");
            var outputs = OutputsRunner.Write(project, msi, folder, project.Outputs);
            all.AddRange(outputs.Diagnostics);
            (written ??= []).AddRange(outputs.Files);
        }

        return Finish(msi, written);
    }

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
        var result = BundleBuilder.Build(project, msi, output, new BundleOptions(stub.FullName, project.Bundle.Offline));
        all.AddRange(result.Diagnostics);
        if (!result.Success || result.OutputPath is null)
            return null;

        if (signing is not null)
            all.AddRange(SigningPipeline.SignPackage(result.OutputPath, signing));

        return result.OutputPath;
    }

    /// <summary>Default MSI path: <c>out/&lt;name&gt;-&lt;version&gt;-&lt;platform&gt;.msi</c> next to the YAML file.</summary>
    internal static string DefaultMsiPath(InstalloProject project, string yamlDir) =>
        Path.Combine(
            yamlDir,
            "out",
            SafeFileName($"{project.Product.Name}-{project.Product.Version}-{project.Platform.ToString().ToLowerInvariant()}.msi"));
}
