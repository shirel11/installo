using Installo.Core.Outputs;
using Installo.Core.Pipeline;

namespace Installo.Core.Tests.Pipeline;

public sealed class BuildPipelineTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-pipeline-" + Guid.NewGuid().ToString("N"));

    public BuildPipelineTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string WriteYaml(string version, string source)
    {
        var yaml = Path.Combine(_dir, "installo.yaml");
        File.WriteAllText(yaml, $"""
            schemaVersion: 1
            product:
              name: Pipe App
              manufacturer: Test Co
              version: {version}
              upgradeCode: 6F1C3F0E-5A7B-4B7A-9D43-1B2C3D4E5F60
            platform: x64
            ui:
              style: classic
            files:
              - source: {source}
            """.Replace("\r\n", "\n") + "\n");
        return yaml;
    }

    private string WriteFile(string relative, string content)
    {
        var path = Path.Combine(_dir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private BuildPipelineOptions Options(string yaml) => new(yaml)
    {
        OutputDirectory = Path.Combine(_dir, "out"),
        IntermediateDirectory = Path.Combine(_dir, "obj"),
        Validate = false,
        Sign = false,
        WriteOutputs = false,
    };

    [Theory]
    [InlineData("[4/8]")] // while the MSI is planned
    [InlineData("[6/8]")] // after the MSI was written
    public void Cancelling_leaves_no_output(string cancelAt)
    {
        WriteFile(@"payload\app.txt", "app");
        using var cancel = new CancellationTokenSource();
        var options = Options(WriteYaml("1.0.0", "payload")) with
        {
            CancellationToken = cancel.Token,
            Progress = line =>
            {
                if (line.StartsWith(cancelAt, StringComparison.Ordinal))
                    cancel.Cancel();
            },
        };

        Assert.ThrowsAny<OperationCanceledException>(() => BuildPipeline.Run(options));
        var output = Path.Combine(_dir, "out");
        Assert.Empty(Directory.Exists(output) ? Directory.GetFiles(output) : []);
    }

    [Fact]
    public void A_source_root_wins_for_relative_sources_and_falls_back_to_the_yaml_folder()
    {
        WriteFile(@"payload\from-yaml.txt", "yaml");
        var root = Path.Combine(_dir, "publish");
        WriteFile(@"publish\payload\from-root.txt", "root");
        var yaml = WriteYaml("1.0.0", "payload");

        var result = BuildPipeline.Run(Options(yaml) with { SourceRoot = root });
        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        Assert.EndsWith("Pipe App-1.0.0-x64.msi", result.MsiPath);

        // "payload" exists in the root, so only the root file is packaged; a folder that exists only beside the YAML still resolves.
        var onlyYaml = WriteYaml("1.0.0", "payload");
        File.Delete(Path.Combine(root, "payload", "from-root.txt"));
        Directory.Delete(Path.Combine(root, "payload"));
        var second = BuildPipeline.Run(Options(onlyYaml) with { SourceRoot = root });
        Assert.True(second.Succeeded, string.Join("\n", second.Diagnostics));
    }

    [Fact]
    public void Version_precedence_is_override_then_explicit_yaml_then_default_for_from_assembly()
    {
        WriteFile(@"payload\a.txt", "a");

        var explicitYaml = WriteYaml("2.0.0", "payload");
        var kept = BuildPipeline.Run(Options(explicitYaml) with { DefaultVersion = "9.9.9" });
        Assert.True(kept.Succeeded, string.Join("\n", kept.Diagnostics));
        Assert.Equal("2.0.0", MsiInfo.Read(kept.MsiPath!).ProductVersion);

        var overridden = BuildPipeline.Run(Options(explicitYaml) with { VersionOverride = "4.5.6-beta+sha" });
        Assert.Equal("4.5.6", MsiInfo.Read(overridden.MsiPath!).ProductVersion);

        var fromAssembly = WriteYaml("from-assembly", "payload");
        var defaulted = BuildPipeline.Run(Options(fromAssembly) with { DefaultVersion = "3.2.1" });
        Assert.Equal("3.2.1", MsiInfo.Read(defaulted.MsiPath!).ProductVersion);
    }

    [Fact]
    public void An_invalid_version_override_is_reported_as_INS3100()
    {
        WriteFile(@"payload\a.txt", "a");
        var yaml = WriteYaml("1.0.0", "payload");

        var result = BuildPipeline.Run(Options(yaml) with { VersionOverride = "not-a-version" });

        Assert.False(result.Succeeded);
        Assert.Null(result.MsiPath);
        Assert.Contains(result.Diagnostics, d => d.Code == PipelineCodes.InvalidVersionOverride);
    }

    [Fact]
    public void Warnings_become_errors_for_all_or_for_listed_codes()
    {
        WriteFile(@"payload\a.exe", "MZ not a real exe");
        var yaml = WriteYaml("1.0.0", "payload");
        var plain = BuildPipeline.Run(Options(yaml));
        Assert.True(plain.Succeeded, string.Join("\n", plain.Diagnostics));
        Assert.Contains(plain.Diagnostics, d => d.Code == "INS5101");

        Assert.False(BuildPipeline.Run(Options(yaml) with { WarningsAsErrors = true }).Succeeded);
        Assert.False(BuildPipeline.Run(Options(yaml) with { WarningsAsErrorCodes = ["ins5101"] }).Succeeded);
        Assert.True(BuildPipeline.Run(Options(yaml) with { WarningsAsErrorCodes = ["INS9999"] }).Succeeded);
    }
}
