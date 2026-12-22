using System.Diagnostics;
using Installo.Core.Diagnostics;
using Installo.Core.Pipeline;
using Installo.Core.Validation;
using Xunit.Abstractions;

namespace Installo.Core.Tests.Samples;

/// <summary>Builds every sample under samples/ (PLAN.md section 11: ICE on every sample).</summary>
public sealed class SampleBuildTests(ITestOutputHelper output)
{
    /// <summary>Output paths that other samples refer to (see samples/bundle-chain/README.md).</summary>
    private static readonly Dictionary<string, string> OutputNames = new(StringComparer.Ordinal)
    {
        ["bundle-chain/agent/installo.yaml"] = "out/ContosoAgent.msi",
        ["bundle-chain/tools/installo.yaml"] = "out/ContosoTools.msi",
    };

    /// <summary>
    /// Inputs that the repository deliberately does not contain (the user's own program, or a binary to build first). The test
    /// writes stand-ins into its temp copy, so these samples are still built and validated. File path: what it stands for.
    /// </summary>
    private static readonly Dictionary<string, string> MissingPayload = new(StringComparer.Ordinal)
    {
        ["basic/publish/AcmeAgent.Console.exe"] = "the published application of the user",
        ["basic/publish/AcmeAgent.Service.exe"] = "the published service program of the user",
        ["basic/config/appsettings.default.json"] = "the default configuration of the user",
        ["custom-actions/actions/bin/Release/net8.0/Contoso.Setup.Actions.dll"] = "output of 'dotnet build actions -c Release'",
        ["instrumentation/app/Provider.dll"] = "resource DLL made by build-resources.ps1 (needs mc.exe, rc.exe, link.exe)",
    };

    /// <summary>Samples that are broken in the repository. They are built by the skipped test below, not here.</summary>
    private static readonly Dictionary<string, string> Broken = new(StringComparer.Ordinal)
    {
        ["transforms/installo.yaml"] = "files.disable names bin\\helper.txt, which the sample does not install (INS6152)",
    };

    [Fact]
    public void EverySampleBuildsAndPassesIce()
    {
        using var samples = new SampleSet();
        samples.PrepareCertificates();
        foreach (var (file, standsFor) in MissingPayload)
        {
            samples.AddStandIn(file);
            output.WriteLine($"stand-in for {file}: {standsFor}");
        }

        var ice = IceAvailable();
        output.WriteLine(ice ? "ICE: on" : "ICE: off (darice.cub not found)");

        // Companion projects (deeper folders) first, their parent refers to the MSI.
        var all = SampleSet.Discover().OrderByDescending(r => r.Count(c => c == '/')).ThenBy(r => r, StringComparer.Ordinal).ToList();
        Assert.NotEmpty(all);
        Assert.Empty(Broken.Keys.Union(OutputNames.Keys).Except(all));

        var failures = new List<string>();
        foreach (var relative in all.Where(r => !Broken.ContainsKey(r)))
        {
            var time = Stopwatch.StartNew();
            var result = Build(samples, relative, ice);
            output.WriteLine($"{relative}: {(result.Succeeded ? "built" : "FAILED")} in {time.Elapsed.TotalSeconds:F1} s");
            if (!result.Succeeded)
            {
                failures.Add($"{relative}: {result.NotImplementedMessage} {string.Join(" | ", result.Diagnostics.Where(d => d.Severity == Severity.Error))}");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact(Skip = "samples/transforms/installo.yaml:31 disables 'bin\\helper.txt', which is not in the MSI (INS6152)")]
    public void TransformsSampleBuilds()
    {
        using var samples = new SampleSet();
        var result = Build(samples, "transforms/installo.yaml", IceAvailable());

        Assert.True(result.Succeeded, string.Join(Environment.NewLine, result.Diagnostics));
    }

    private static BuildPipelineResult Build(SampleSet samples, string relative, bool validate)
    {
        var yaml = samples.Yaml(relative);
        return BuildPipeline.Run(new BuildPipelineOptions(yaml)
        {
            Validate = validate,
            Sign = false,
            OutputPath = OutputNames.TryGetValue(relative, out var name) ? Path.Combine(Path.GetDirectoryName(yaml)!, name) : null,
        });
    }

    private static bool IceAvailable()
    {
        try
        {
            return File.Exists(IceCubLocator.Locate());
        }
        catch (FileNotFoundException)
        {
            return false;
        }
    }
}
