using Installo.Core.Build;
using Installo.Core.Detect;
using Installo.Core.Ids;
using Installo.Core.Outputs;
using Installo.Core.Parsing;
using Installo.Core.Pipeline;

namespace Installo.Core.Tests.Pipeline;

/// <summary>A version "from the program" must be resolved once and used by the file name, the package and the bundle name.</summary>
public sealed class ProgramVersionBuildTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-progver-" + Guid.NewGuid().ToString("N"));

    public ProgramVersionBuildTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>Writes a project whose files come from a folder rule: a managed apphost (without a version) next to its dll (with one).</summary>
    private string WriteProject(bool withVersionedDll)
    {
        var publish = Path.Combine(_dir, "publish");
        Directory.CreateDirectory(publish);
        File.Copy(AppHost(), Path.Combine(publish, "Mill.exe"));
        if (withVersionedDll)
        {
            File.Copy(typeof(BuildPipeline).Assembly.Location, Path.Combine(publish, "Mill.dll"));
        }

        var yaml = Path.Combine(_dir, "installo.yaml");
        File.WriteAllText(yaml, """
            schemaVersion: 1
            product:
              name: 3-Axis Mill Controller
              manufacturer: Contoso
              version: from-assembly
              upgradeCode: 6F1C3F0E-5A7B-4B7A-9D43-1B2C3D4E5F70
            platform: x64
            ui:
              style: classic
            files:
              - source: publish
            """.Replace("\r\n", "\n") + "\n");
        return yaml;
    }

    /// <summary>A real unpatched apphost when the .NET SDK has one, else a stand-in without any version resource.</summary>
    private string AppHost()
    {
        var packs = Path.Combine(Environment.GetEnvironmentVariable("DOTNET_ROOT") ?? @"C:\Program Files\dotnet", "packs", "Microsoft.NETCore.App.Host.win-x64");
        if (Directory.Exists(packs))
        {
            var found = Directory.GetFiles(packs, "apphost.exe", SearchOption.AllDirectories).OrderDescending().FirstOrDefault();
            if (found is not null && ExecutableVersionReader.Read(found) is null)
            {
                return found;
            }
        }

        var stub = Path.Combine(_dir, "stub-apphost.exe");
        File.WriteAllText(stub, "apphost without a version resource");
        return stub;
    }

    private BuildPipelineOptions Options(string yaml) => new(yaml)
    {
        OutputDirectory = Path.Combine(_dir, "out"),
        IntermediateDirectory = Path.Combine(_dir, "obj"),
        Validate = false,
        Sign = false,
        WriteOutputs = false,
    };

    [Fact]
    public void A_version_from_the_program_is_used_for_the_file_name_and_the_package()
    {
        var yaml = WriteProject(withVersionedDll: true);
        var dll = Path.Combine(_dir, "publish", "Mill.dll");
        var found = MsiVersion.Parse(ExecutableVersionReader.Read(Path.Combine(_dir, "publish", "Mill.exe"))!.Version);
        // A non-zero 4th field is kept (1.0.0.1 stays 1.0.0.1); a trailing .0 is dropped.
        var expected = found.Revision is > 0 ? found.ToString() : $"{found.Major}.{found.Minor}.{found.Build}";
        Assert.Equal(dll, ExecutableVersionReader.Read(Path.Combine(_dir, "publish", "Mill.exe"))!.File);

        var result = BuildPipeline.Run(Options(yaml));

        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        Assert.NotEqual("0.0.0", expected);
        Assert.Equal($"3-Axis Mill Controller-{expected}-x64.msi", Path.GetFileName(result.MsiPath));
        Assert.Equal(expected, MsiInfo.Read(result.MsiPath!).ProductVersion);
        Assert.DoesNotContain("0.0.0", Path.GetFileName(result.MsiPath), StringComparison.Ordinal);

        // The default path used by sign/outputs/test resolves to the very same file.
        var project = ProjectLoader.LoadFile(yaml, new ParseOptions()).Project!;
        Assert.Equal(Path.GetFullPath(result.MsiPath!), Path.GetFullPath(Path.Combine(_dir, "out", Path.GetFileName(BuildPipeline.DefaultMsiPath(project, _dir)))));
    }

    [Fact]
    public void A_version_that_cannot_be_read_fails_the_build_instead_of_using_0_0_0()
    {
        var yaml = WriteProject(withVersionedDll: false);

        var result = BuildPipeline.Run(Options(yaml));

        Assert.False(result.Succeeded);
        Assert.Null(result.MsiPath);
        Assert.Contains(result.Diagnostics, d => d.Code == BuildCodes.VersionFromAssembly);
        Assert.False(Directory.Exists(Path.Combine(_dir, "out")) && Directory.GetFiles(Path.Combine(_dir, "out"), "*.msi").Length > 0);
        var project = ProjectLoader.LoadFile(yaml, new ParseOptions()).Project!;
        Assert.DoesNotContain("0.0.0", BuildPipeline.DefaultMsiPath(project, _dir), StringComparison.Ordinal);
    }
}
