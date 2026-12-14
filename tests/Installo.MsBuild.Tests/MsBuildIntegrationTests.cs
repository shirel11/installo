using Installo.Core.Outputs;

namespace Installo.MsBuild.Tests;

/// <summary>Marks a test that needs Visual Studio's MSBuild.exe; it is skipped on machines without it.</summary>
public sealed class VisualStudioFactAttribute : FactAttribute
{
    /// <summary>Skips the test when MSBuild.exe is not installed.</summary>
    public VisualStudioFactAttribute()
    {
        if (!File.Exists(PackageFixture.VisualStudioMsBuild))
            Skip = "Visual Studio MSBuild.exe not found: " + PackageFixture.VisualStudioMsBuild;
    }
}

/// <summary>Shared by every test class so the packages are packed only once per run.</summary>
[CollectionDefinition(Name)]
public sealed class PackageCollection : ICollectionFixture<PackageFixture>
{
    /// <summary>Collection name.</summary>
    public const string Name = "Installo packages";
}

[Collection(PackageCollection.Name)]
public sealed class MsBuildIntegrationTests(PackageFixture fixture)
{
    private const string Yaml = """
        schemaVersion: 1
        product:
          name: Demo App
          manufacturer: Test Co
          version: {0}
          upgradeCode: 6F1C3F0E-5A7B-4B7A-9D43-1B2C3D4E5F60
        platform: x64
        scope: perMachine
        ui:
          style: classic
        files:
          - source: {1}
        """;

    // NoWarn keeps the (expected) unsigned binary warnings out of the way unless a test is about warnings.
    private const string Quiet = " -p:NoWarn=INS5101";

    private static string AppProject(string extra = "") => $"""
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <OutputType>Exe</OutputType>
            <TargetFramework>net10.0</TargetFramework>
            <Version>2.3.4</Version>
            <InstalloProject>installo.yaml</InstalloProject>
            <InstalloBuildOnPublish>true</InstalloBuildOnPublish>
            {extra}
          </PropertyGroup>
          <ItemGroup>
            <PackageReference Include="Installo.Build" Version="{PackageFixture.PackageVersion}" PrivateAssets="all" />
          </ItemGroup>
        </Project>
        """;

    private Workspace CreateApp(string yamlVersion = "from-assembly", string extra = "")
    {
        var ws = fixture.CreateWorkspace();
        ws.Write(@"App\App.csproj", AppProject(extra));
        ws.Write(@"App\Program.cs", "System.Console.WriteLine(\"hi\");");
        ws.Write(@"App\installo.yaml", string.Format(Yaml, yamlVersion, "."));
        return ws;
    }

    private Workspace CreateSetup(string yamlVersion, string projectExtra = "")
    {
        var ws = fixture.CreateWorkspace();
        ws.Write(@"App\App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net10.0</TargetFramework>
                <Version>7.0.0</Version>
              </PropertyGroup>
            </Project>
            """);
        ws.Write(@"App\Program.cs", "System.Console.WriteLine(\"hi\");");
        ws.Write(@"Setup\Setup.installoproj", $"""
            <Project Sdk="Installo.Sdk/{PackageFixture.PackageVersion}">
              <PropertyGroup>
                {projectExtra}
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="..\App\App.csproj" Publish="true" />
              </ItemGroup>
            </Project>
            """);
        ws.Write(@"Setup\installo.yaml", string.Format(Yaml, yamlVersion, "App"));
        return ws;
    }

    private static string Msi(Workspace ws, string folder, string name) => ws.FullPath(Path.Combine(folder, name));

    [Fact]
    public void Publish_builds_the_msi_with_the_project_version_skips_when_unchanged_and_clean_removes_it()
    {
        var ws = CreateApp();
        var msi = Msi(ws, @"App\bin\Release", "Demo App-2.3.4-x64.msi");

        var first = ws.Dotnet("App", "publish -c Release" + Quiet + " -v n");
        Assert.True(first.ExitCode == 0, first.Output);
        Assert.True(File.Exists(msi), first.Output);
        Assert.Equal("2.3.4", MsiInfo.Read(msi).ProductVersion);
        Assert.Contains("installo: [1/8] Parsing", first.Output);

        // The publish folder is the source root: the published app, not the project folder (no obj\ files).
        Assert.DoesNotContain(@"obj\Release", string.Join('\n', Directory.EnumerateFiles(ws.FullPath(@"App\bin\Release\net10.0\publish"))));

        // Nothing changed: the MSI step is skipped (the final path is still reported).
        var second = ws.Dotnet("App", "publish -c Release" + Quiet + " -v n");
        Assert.True(second.ExitCode == 0, second.Output);
        Assert.DoesNotContain("installo: [1/8] Parsing", second.Output);
        Assert.Contains(msi, second.Output);

        // The YAML changed: it is built again.
        File.SetLastWriteTimeUtc(ws.FullPath(@"App\installo.yaml"), DateTime.UtcNow.AddSeconds(5));
        var third = ws.Dotnet("App", "publish -c Release" + Quiet + " -v n");
        Assert.True(third.ExitCode == 0, third.Output);
        Assert.Contains("installo: [1/8] Parsing", third.Output);

        var clean = ws.Dotnet("App", "clean -c Release");
        Assert.True(clean.ExitCode == 0, clean.Output);
        Assert.False(File.Exists(msi), "dotnet clean must remove the MSI");
    }

    [Fact]
    public void InstalloVersion_overrides_the_project_version_and_an_explicit_yaml_version_beats_it()
    {
        var overridden = CreateApp();
        var run = overridden.Dotnet("App", "publish -c Release -p:InstalloVersion=9.8.7" + Quiet);
        Assert.True(run.ExitCode == 0, run.Output);
        Assert.True(File.Exists(Msi(overridden, @"App\bin\Release", "Demo App-9.8.7-x64.msi")), run.Output);

        var explicitYaml = CreateApp(yamlVersion: "1.5.0");
        var run2 = explicitYaml.Dotnet("App", "publish -c Release" + Quiet);
        Assert.True(run2.ExitCode == 0, run2.Output);
        Assert.True(File.Exists(Msi(explicitYaml, @"App\bin\Release", "Demo App-1.5.0-x64.msi")), run2.Output);
    }

    [Fact]
    public void A_broken_yaml_becomes_an_msbuild_error_with_file_line_column_and_code()
    {
        var ws = CreateApp();
        ws.Write(@"App\installo.yaml", string.Format(Yaml, "from-assembly", ".") + "\nplatfrom: x64\n");

        var run = ws.Dotnet("App", "publish -c Release" + Quiet);

        Assert.NotEqual(0, run.ExitCode);
        Assert.Matches(@"installo\.yaml\(\d+,\d+\): error INS1002: Unknown key 'platfrom'", run.Output);
    }

    [Fact]
    public void TreatWarningsAsErrors_and_InstalloWarningsAsErrors_turn_the_unsigned_binary_warning_into_an_error()
    {
        var warned = CreateApp();
        var plain = warned.Dotnet("App", "publish -c Release");
        Assert.True(plain.ExitCode == 0, plain.Output);
        Assert.Contains("warning INS5101", plain.Output);

        var strict = CreateApp(extra: "<InstalloWarningsAsErrors>INS5101</InstalloWarningsAsErrors>");
        var failed = strict.Dotnet("App", "publish -c Release");
        Assert.NotEqual(0, failed.ExitCode);
        Assert.Contains("error INS5101", failed.Output);

        var all = CreateApp();
        var failedAll = all.Dotnet("App", "publish -c Release -p:InstalloTreatWarningsAsErrors=true");
        Assert.NotEqual(0, failedAll.ExitCode);
        Assert.Contains("error INS5101", failedAll.Output);
    }

    [Fact]
    public void Installoproj_publishes_the_referenced_app_builds_the_msi_incrementally_and_clean_removes_it()
    {
        // The app and the setup project say 7.0.0 but the YAML sets 3.1.0: the YAML wins.
        var ws = CreateSetup("3.1.0");
        var msi = Msi(ws, @"Setup\bin\Debug", "Demo App-3.1.0-x64.msi");

        var first = ws.Dotnet("Setup", "build Setup.installoproj" + Quiet + " -v n");
        Assert.True(first.ExitCode == 0, first.Output);
        Assert.True(File.Exists(msi), first.Output);
        Assert.Contains("installo: [1/8] Parsing", first.Output);
        Assert.True(File.Exists(ws.FullPath(@"Setup\obj\installo\publish\App\App.dll")), "the referenced app must be published");

        var second = ws.Dotnet("Setup", "build Setup.installoproj" + Quiet + " -v n");
        Assert.True(second.ExitCode == 0, second.Output);
        Assert.DoesNotContain("installo: [1/8] Parsing", second.Output);

        var clean = ws.Dotnet("Setup", "clean Setup.installoproj");
        Assert.True(clean.ExitCode == 0, clean.Output);
        Assert.False(File.Exists(msi), "dotnet clean must remove the MSI");
    }

    [Fact]
    public void Installoproj_uses_the_project_version_for_from_assembly_and_reports_yaml_errors()
    {
        var ws = CreateSetup("from-assembly", "<Version>7.0.0</Version>");
        var run = ws.Dotnet("Setup", "build Setup.installoproj" + Quiet);
        Assert.True(run.ExitCode == 0, run.Output);
        Assert.True(File.Exists(Msi(ws, @"Setup\bin\Debug", "Demo App-7.0.0-x64.msi")), run.Output);

        ws.Write(@"Setup\installo.yaml", string.Format(Yaml, "from-assembly", "App") + "\nplatfrom: x64\n");
        var broken = ws.Dotnet("Setup", "build Setup.installoproj" + Quiet);
        Assert.NotEqual(0, broken.ExitCode);
        Assert.Matches(@"installo\.yaml\(\d+,\d+\): error INS1002", broken.Output);
    }

    [VisualStudioFact]
    public void Visual_Studio_MSBuild_builds_an_app_on_publish_and_reports_yaml_errors()
    {
        var ws = CreateApp();
        var restore = ws.Dotnet("App", "restore");
        Assert.True(restore.ExitCode == 0, restore.Output);

        var ok = ws.MsBuildExe("App", "App.csproj -t:Publish -p:Configuration=Release -v:m" + Quiet);
        Assert.True(ok.ExitCode == 0, ok.Output);
        Assert.True(File.Exists(Msi(ws, @"App\bin\Release", "Demo App-2.3.4-x64.msi")), ok.Output);

        ws.Write(@"App\installo.yaml", string.Format(Yaml, "from-assembly", ".") + "\nplatfrom: x64\n");
        var broken = ws.MsBuildExe("App", "App.csproj -t:Publish -p:Configuration=Release -v:m" + Quiet);
        Assert.NotEqual(0, broken.ExitCode);
        Assert.Matches(@"installo\.yaml\(\d+,\d+\): error INS1002", broken.Output);
    }

    [VisualStudioFact]
    public void Visual_Studio_MSBuild_builds_an_installoproj()
    {
        var ws = CreateSetup("3.1.0");
        var run = ws.MsBuildExe("Setup", "Setup.installoproj -restore -p:Configuration=Release -v:m" + Quiet);
        Assert.True(run.ExitCode == 0, run.Output);
        Assert.True(File.Exists(Msi(ws, @"Setup\bin\Release", "Demo App-3.1.0-x64.msi")), run.Output);
    }
}
