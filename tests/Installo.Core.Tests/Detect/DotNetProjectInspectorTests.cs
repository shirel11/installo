using Installo.Core.Detect;
using Installo.Core.Import;

namespace Installo.Core.Tests.Detect;

public sealed class DotNetProjectInspectorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-inspect-" + Guid.NewGuid().ToString("N"));

    public DotNetProjectInspectorTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string relative, string content)
    {
        var path = Path.Combine(_dir, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void Console_project_reads_metadata_and_publish_folder()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "App", "bin", "Release", "net8.0", "win-x64", "publish"));
        var proj = Write("App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework>
                <RuntimeIdentifier>win-x64</RuntimeIdentifier><SelfContained>true</SelfContained>
                <Product>My App</Product><Company>Acme</Company><VersionPrefix>1.2.3</VersionPrefix>
                <Description>Does things</Description><ApplicationIcon>app.ico</ApplicationIcon>
                <AssemblyName>myapp</AssemblyName>
              </PropertyGroup>
            </Project>
            """);

        var result = DotNetProjectInspector.Inspect(proj, _dir);

        Assert.Equal("project", result.Kind);
        var p = Assert.Single(result.Projects);
        Assert.Equal("App/App.csproj", p.Path);
        Assert.Equal("exe", p.OutputType);
        Assert.Equal("console", p.AppKind);
        Assert.Equal("My App", p.Product);
        Assert.Equal("Acme", p.Company);
        Assert.Equal("1.2.3", p.Version);
        Assert.Equal("App/app.ico", p.Icon);
        Assert.True(p.SelfContained);
        Assert.Equal("myapp.exe", p.ExeName);
        Assert.Equal("App/bin/Release/net8.0/win-x64/publish/", p.PublishDir);
        Assert.True(p.PublishDirExists);
    }

    [Fact]
    public void Directory_build_props_supplies_values_and_the_project_overrides_them()
    {
        Write("Directory.Build.props", "<Project><PropertyGroup><Company>Acme</Company><Product>Outer</Product></PropertyGroup></Project>");
        var proj = Write("src/App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>WinExe</OutputType><TargetFramework>net8.0-windows</TargetFramework>
            <UseWPF>true</UseWPF><Product>Inner</Product></PropertyGroup></Project>
            """);

        var p = DotNetProjectInspector.Inspect(proj, _dir).Projects[0];

        Assert.Equal("Acme", p.Company);
        Assert.Equal("Inner", p.Product);
        Assert.Equal("winexe", p.OutputType);
        Assert.Equal("desktop", p.AppKind);
        Assert.Null(p.Version);
        Assert.Null(p.Icon);
        Assert.Equal("src/App/bin/Release/net8.0-windows/publish/", p.PublishDir);
        Assert.False(p.PublishDirExists);
    }

    [Fact]
    public void Web_sdk_is_aspnet_and_an_exe_by_default()
    {
        var proj = Write("Web/Web.csproj", """<Project Sdk="Microsoft.NET.Sdk.Web"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>""");
        var p = DotNetProjectInspector.Inspect(proj, _dir).Projects[0];
        Assert.Equal("aspnet", p.AppKind);
        Assert.Equal("exe", p.OutputType);
        Assert.Equal("Web.exe", p.ExeName);
    }

    [Fact]
    public void Worker_with_windows_services_is_a_service_and_without_it_a_worker()
    {
        var service = Write("Svc/Svc.csproj", """
            <Project Sdk="Microsoft.NET.Sdk.Worker"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
            <ItemGroup><PackageReference Include="Microsoft.Extensions.Hosting.WindowsServices" Version="8.0.0" /></ItemGroup></Project>
            """);
        var worker = Write("Wrk/Wrk.csproj", """<Project Sdk="Microsoft.NET.Sdk.Worker"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>""");
        Assert.Equal("service", DotNetProjectInspector.Inspect(service, _dir).Projects[0].AppKind);
        Assert.Equal("worker", DotNetProjectInspector.Inspect(worker, _dir).Projects[0].AppKind);
    }

    [Fact]
    public void Multiple_target_frameworks_prefer_the_windows_one_and_a_library_has_no_exe()
    {
        var multi = Write("Multi/Multi.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFrameworks>net8.0;net8.0-windows</TargetFrameworks></PropertyGroup></Project>""");
        var lib = Write("Lib/Lib.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>""");
        Assert.Equal("net8.0-windows", DotNetProjectInspector.Inspect(multi, _dir).Projects[0].TargetFramework);
        var l = DotNetProjectInspector.Inspect(lib, _dir).Projects[0];
        Assert.Equal("library", l.AppKind);
        Assert.Null(l.ExeName);
    }

    [Fact]
    public void Sln_lists_projects_and_main_skips_test_projects_and_prefers_exe()
    {
        Write("Core/Core.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>""");
        Write("Core.Tests/Core.Tests.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>""");
        Write("Other/Other.csproj", """
            <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup>
            <ItemGroup><PackageReference Include="xunit" Version="2.9.0" /></ItemGroup></Project>
            """);
        Write("Cli/Cli.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>""");
        var sln = Write("All.sln", """
            Microsoft Visual Studio Solution File, Format Version 12.00
            Project("{9A19103F-16F7-4668-BE54-9A1E7A4F7556}") = "Core", "Core\Core.csproj", "{11111111-1111-1111-1111-111111111111}"
            EndProject
            Project("{9A19103F-16F7-4668-BE54-9A1E7A4F7556}") = "Core.Tests", "Core.Tests\Core.Tests.csproj", "{22222222-2222-2222-2222-222222222222}"
            EndProject
            Project("{9A19103F-16F7-4668-BE54-9A1E7A4F7556}") = "Other", "Other\Other.csproj", "{33333333-3333-3333-3333-333333333333}"
            EndProject
            Project("{9A19103F-16F7-4668-BE54-9A1E7A4F7556}") = "Cli", "Cli\Cli.csproj", "{44444444-4444-4444-4444-444444444444}"
            EndProject
            Project("{2150E333-8FDC-42A3-9474-1A3956D46DE8}") = "Folder", "Folder", "{55555555-5555-5555-5555-555555555555}"
            EndProject
            """);

        var result = DotNetProjectInspector.Inspect(sln, _dir);

        Assert.Equal("solution", result.Kind);
        Assert.Equal(4, result.Projects.Count);
        Assert.Equal("Cli", result.Projects[result.Main].Name);
        Assert.True(result.Projects.Single(p => p.Name == "Other").IsTestProject);
    }

    [Fact]
    public void Slnx_is_read_as_xml()
    {
        Write("A/A.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>""");
        Write("B/B.fsproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>""");
        var slnx = Write("All.slnx", """<Solution><Folder Name="/x/"><Project Path="B/B.fsproj" /></Folder><Project Path="A/A.csproj" /><Project Path="Missing/M.csproj" /></Solution>""");

        var result = DotNetProjectInspector.Inspect(slnx, _dir);

        Assert.Equal(["B/B.fsproj", "A/A.csproj"], result.Projects.Select(p => p.Path));
        Assert.Equal("A", result.Projects[result.Main].Name);
    }

    [Fact]
    public void Missing_and_unsupported_files_throw()
    {
        Assert.Throws<ProjectInspectionException>(() => DotNetProjectInspector.Inspect(Path.Combine(_dir, "nope.csproj"), _dir));
        var txt = Write("a.txt", "x");
        Assert.Throws<ProjectInspectionException>(() => DotNetProjectInspector.Inspect(txt, _dir));
    }
}
