using Installo.Core.Detect;

namespace Installo.Core.Tests.Detect;

public sealed class SuggestionEngineTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "installo-suggest-" + Guid.NewGuid().ToString("N"));
    private readonly string _publish;

    public SuggestionEngineTests()
    {
        _publish = Path.Combine(_root, "publish");
        Directory.CreateDirectory(_publish);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Put(string name, string text, string? folder = null)
    {
        var path = Path.Combine(folder ?? _publish, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private string Pe(string name, int subsystem = PeBuilder.Gui, string[]? imports = null, bool signed = false, bool managed = false)
    {
        var path = Path.Combine(_publish, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        PeBuilder.Write(path, subsystem, imports, signed, managed);
        return path;
    }

    private static string RuntimeConfig(string framework, string version, bool selfContained = false) => (selfContained
        ? """{"runtimeOptions":{"includedFrameworks":[{"name":"FW","version":"VER"}]}}"""
        : """{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"FW","version":"VER"}}}""")
        .Replace("FW", framework).Replace("VER", version);

    private IReadOnlyList<Suggestion> Suggest(string? project = null, string? yamlDir = null) => SuggestionEngine.Suggest(_publish, project, yamlDir);

    private IReadOnlyList<Suggestion> Of(string kind, string? project = null) => Suggest(project).Where(s => s.Kind == kind).ToList();

    // ---- PE reader -------------------------------------------------------------------------------------------

    [Fact]
    public void PeReader_reads_subsystem_imports_signature_and_clr_header()
    {
        var gui = Pe("a.exe", PeBuilder.Gui, ["KERNEL32.dll", "VCRUNTIME140.dll"], signed: true);
        var console = Pe("b.dll", PeBuilder.Console, [], managed: true);

        var a = PeReader.Read(gui)!;
        Assert.True(a.IsGui);
        Assert.True(a.Is64Bit);
        Assert.True(a.HasSignature);
        Assert.False(a.IsManaged);
        Assert.Equal(["KERNEL32.dll", "VCRUNTIME140.dll"], a.Imports);

        var b = PeReader.Read(console)!;
        Assert.True(b.IsConsole);
        Assert.False(b.HasSignature);
        Assert.True(b.IsManaged);
        Assert.Empty(b.Imports);
    }

    [Fact]
    public void PeReader_returns_null_for_files_that_are_not_pe()
    {
        Assert.Null(PeReader.Read(Put("text.dll", "not a pe file at all, but long enough to have a header area........")));
        Assert.Null(PeReader.Read(Path.Combine(_publish, "missing.exe")));
    }

    // ---- prerequisites ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Microsoft.NETCore.App", "8.0.0", "dotnet-runtime-8")]
    [InlineData("Microsoft.WindowsDesktop.App", "9.0.1", "dotnet-desktop-9")]
    [InlineData("Microsoft.AspNetCore.App", "10.0.0", "aspnetcore-10")]
    public void Framework_dependent_app_needs_the_matching_catalog_prerequisite(string framework, string version, string id)
    {
        Put("App.runtimeconfig.json", RuntimeConfig(framework, version));

        var s = Assert.Single(Of(SuggestionKinds.Prerequisite));

        Assert.Equal($"prerequisites:\n  - id: {id}\n", s.Yaml);
        Assert.Equal(SuggestionConfidence.High, s.Confidence);
        Assert.Equal("prerequisites", s.Section);
        Assert.Contains("App.runtimeconfig.json", s.Reason);
    }

    [Fact]
    public void Self_contained_app_needs_no_dotnet_prerequisite()
    {
        Put("App.runtimeconfig.json", RuntimeConfig("Microsoft.NETCore.App", "8.0.0", selfContained: true));
        Assert.Empty(Of(SuggestionKinds.Prerequisite));
    }

    [Fact]
    public void Framework_without_a_catalog_entry_is_a_low_confidence_note_with_a_comment_snippet()
    {
        Put("App.runtimeconfig.json", RuntimeConfig("Microsoft.NETCore.App", "6.0.0"));

        var s = Assert.Single(Of(SuggestionKinds.Prerequisite));

        Assert.Equal(SuggestionConfidence.Low, s.Confidence);
        Assert.StartsWith("#", s.Yaml);
    }

    [Fact]
    public void Several_runtimeconfig_files_give_one_suggestion_per_framework_with_the_highest_version()
    {
        Put("A.runtimeconfig.json", RuntimeConfig("Microsoft.NETCore.App", "8.0.0"));
        Put("B.runtimeconfig.json", RuntimeConfig("Microsoft.NETCore.App", "9.0.0"));

        var s = Assert.Single(Of(SuggestionKinds.Prerequisite));

        Assert.Contains("dotnet-runtime-9", s.Yaml);
    }

    [Fact]
    public void Native_file_that_imports_the_vc_runtime_without_shipping_it_suggests_the_redistributable()
    {
        Pe("Native.exe", imports: ["KERNEL32.dll", "VCRUNTIME140.dll", "MSVCP140.dll"]);

        var s = Assert.Single(Of(SuggestionKinds.Prerequisite));

        Assert.Contains("vcredist-2015-2022", s.Yaml);
        Assert.Contains("Native.exe", s.Reason);
    }

    [Fact]
    public void Shipped_vc_runtime_or_dotnet_runtime_files_do_not_trigger_it()
    {
        Pe("Native.exe", imports: ["VCRUNTIME140.dll"]);
        Pe("vcruntime140.dll");
        Assert.Empty(Of(SuggestionKinds.Prerequisite));

        Pe("coreclr.dll", imports: ["VCRUNTIME140.dll"]);
        File.Delete(Path.Combine(_publish, "Native.exe"));
        File.Delete(Path.Combine(_publish, "vcruntime140.dll"));
        Assert.Empty(Of(SuggestionKinds.Prerequisite));
    }

    [Fact]
    public void WebView2_dll_suggests_the_webview2_runtime()
    {
        Pe("Microsoft.Web.WebView2.Core.dll", managed: true);

        var s = Assert.Single(Of(SuggestionKinds.Prerequisite));

        Assert.Contains("id: webview2", s.Yaml);
    }

    [Fact]
    public void Windows_app_sdk_bootstrap_without_the_runtime_dll_suggests_the_sdk_and_self_contained_does_not()
    {
        Pe("Microsoft.WindowsAppRuntime.Bootstrap.dll");
        var s = Assert.Single(Of(SuggestionKinds.Prerequisite));
        Assert.Contains("windows-app-sdk", s.Yaml);

        Pe("Microsoft.WindowsAppRuntime.dll");
        Assert.Empty(Of(SuggestionKinds.Prerequisite));
    }

    // ---- services --------------------------------------------------------------------------------------------

    [Fact]
    public void Windows_services_package_in_deps_json_suggests_a_service_entry()
    {
        Put("Worker.deps.json", """{"libraries":{"Microsoft.Extensions.Hosting.WindowsServices/8.0.0":{"type":"package"}}}""");
        Pe("Worker.exe", PeBuilder.Console);

        var s = Assert.Single(Of(SuggestionKinds.Service));

        Assert.Equal(SuggestionConfidence.High, s.Confidence);
        Assert.Contains("services:\n  - name: Worker\n", s.Yaml);
        Assert.Contains("executable: Worker.exe", s.Yaml);
        Assert.Contains("account: LocalService", s.Yaml);
        Assert.Contains("start: delayedAuto", s.Yaml);
        Assert.DoesNotContain(Of(SuggestionKinds.MainExecutable), m => m.Section == "shortcuts");
    }

    [Fact]
    public void Service_is_found_from_the_project_kind_when_the_publish_folder_is_empty()
    {
        var project = Put("Svc.csproj", """
            <Project Sdk="Microsoft.NET.Sdk.Worker"><PropertyGroup><OutputType>Exe</OutputType>
            <TargetFramework>net8.0</TargetFramework></PropertyGroup>
            <ItemGroup><PackageReference Include="Microsoft.Extensions.Hosting.WindowsServices" Version="8.0.0" /></ItemGroup></Project>
            """, _root);

        var s = Assert.Single(Of(SuggestionKinds.Service, project));

        Assert.Contains("executable: Svc.exe", s.Yaml);
    }

    [Fact]
    public void A_plain_console_app_is_not_a_service()
    {
        Put("Tool.deps.json", """{"libraries":{"Newtonsoft.Json/13.0.1":{"type":"package"}}}""");
        Pe("Tool.exe", PeBuilder.Console);
        Assert.Empty(Of(SuggestionKinds.Service));
    }

    // ---- web apps --------------------------------------------------------------------------------------------

    [Fact]
    public void Kestrel_endpoints_and_urls_in_appsettings_give_firewall_and_reservation_suggestions()
    {
        Put("Web.runtimeconfig.json", RuntimeConfig("Microsoft.AspNetCore.App", "8.0.0"));
        Put("appsettings.json", """
            {
              // comments and trailing commas are allowed in appsettings
              "Kestrel": { "Endpoints": { "Http": { "Url": "http://*:8080" }, "Https": { "Url": "https://0.0.0.0:8443", }, } },
            }
            """);
        Put("appsettings.Development.json", """{"Urls":"http://localhost:9999"}""");

        var firewall = Assert.Single(Of(SuggestionKinds.Firewall));
        var reservation = Assert.Single(Of(SuggestionKinds.UrlReservation));

        Assert.Equal(SuggestionConfidence.High, firewall.Confidence);
        Assert.Contains("port: \"8080,8443\"", firewall.Yaml);
        Assert.Contains("protocol: tcp", firewall.Yaml);
        Assert.DoesNotContain("9999", firewall.Yaml);
        Assert.Equal("firewall", firewall.Section);
        Assert.Contains("url: http://+:8080/", reservation.Yaml);
        Assert.Contains("url: https://+:8443/", reservation.Yaml);
        Assert.Equal(SuggestionConfidence.Low, reservation.Confidence);
    }

    [Fact]
    public void Launch_settings_of_the_project_are_used_when_the_project_is_known_and_local_only_urls_are_low_confidence()
    {
        Put("Web.runtimeconfig.json", RuntimeConfig("Microsoft.AspNetCore.App", "8.0.0"));
        var project = Put("Web.csproj", """<Project Sdk="Microsoft.NET.Sdk.Web"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>""", _root);
        Put(Path.Combine("Properties", "launchSettings.json"), """
            {"profiles":{"http":{"commandName":"Project","applicationUrl":"http://localhost:5123;https://localhost:7123"},
                         "IIS Express":{"commandName":"IISExpress","applicationUrl":"http://localhost:1111"}}}
            """, _root);

        var firewall = Assert.Single(Of(SuggestionKinds.Firewall, project));

        Assert.Equal(SuggestionConfidence.Low, firewall.Confidence);
        Assert.Contains("port: \"5123,7123\"", firewall.Yaml);
        Assert.Contains("local", firewall.Reason);
    }

    [Fact]
    public void Web_app_without_any_address_falls_back_to_the_default_port_at_low_confidence()
    {
        Put("Web.runtimeconfig.json", RuntimeConfig("Microsoft.AspNetCore.App", "8.0.0"));

        var firewall = Assert.Single(Of(SuggestionKinds.Firewall));

        Assert.Contains("port: 5000", firewall.Yaml);
        Assert.Equal(SuggestionConfidence.Low, firewall.Confidence);
    }

    [Fact]
    public void Non_web_apps_get_no_firewall_suggestion()
    {
        Put("App.runtimeconfig.json", RuntimeConfig("Microsoft.NETCore.App", "8.0.0"));
        Assert.Empty(Of(SuggestionKinds.Firewall));
    }

    // ---- license, executable, icon, config, signing, files --------------------------------------------------

    [Fact]
    public void License_files_are_found_in_the_publish_folder_and_the_project_folders_and_eula_wins()
    {
        Put("LICENSE.txt", "MIT");
        Assert.Contains("license: ./LICENSE.txt", Assert.Single(Of(SuggestionKinds.License)).Yaml.Replace("\r", ""), StringComparison.Ordinal);

        Put("EULA.rtf", "{\\rtf1}");
        var s = Assert.Single(Of(SuggestionKinds.License));
        Assert.Contains("EULA.rtf", s.Yaml);
        Assert.Equal(SuggestionConfidence.High, s.Confidence);
        Assert.Equal("product", s.Section);
    }

    [Fact]
    public void License_paths_are_relative_to_the_yaml_folder_when_it_is_given()
    {
        Put("LICENSE.md", "MIT");
        var s = Assert.Single(Suggest(yamlDir: _root), x => x.Kind == SuggestionKinds.License);
        Assert.Contains("license: ./publish/LICENSE.md", s.Yaml);
    }

    [Fact]
    public void License_without_a_supported_extension_is_not_suggested()
    {
        Put("LICENSE", "MIT");
        Put("license.html", "<html/>");
        Assert.Empty(Of(SuggestionKinds.License));
    }

    [Fact]
    public void Gui_executable_gets_a_start_menu_shortcut_and_a_console_tool_gets_a_path_entry()
    {
        Pe("My App.exe", PeBuilder.Gui, signed: true);
        var shortcut = Assert.Single(Of(SuggestionKinds.MainExecutable));
        Assert.Equal(SuggestionConfidence.High, shortcut.Confidence);
        Assert.Equal("shortcuts", shortcut.Section);
        Assert.Contains("target: My App.exe", shortcut.Yaml);
        Assert.Contains("location: startMenu", shortcut.Yaml);

        File.Delete(Path.Combine(_publish, "My App.exe"));
        Pe("tool.exe", PeBuilder.Console, signed: true);
        var path = Assert.Single(Of(SuggestionKinds.MainExecutable));
        Assert.Equal("environment", path.Section);
        Assert.Contains("name: PATH", path.Yaml);
    }

    [Fact]
    public void Ico_file_in_the_publish_folder_is_suggested_as_the_product_icon()
    {
        Pe("App.exe", signed: true);
        Put("app.ico", "ico");

        var icon = Assert.Single(Of(SuggestionKinds.Icon));

        Assert.Contains("icon: ./app.ico", icon.Yaml);
        Assert.Equal("product", icon.Section);
    }

    [Fact]
    public void Application_icon_of_the_project_wins_at_high_confidence()
    {
        Pe("App.exe", signed: true);
        Put("other.ico", "ico");
        var project = Put("App.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>WinExe</OutputType><TargetFramework>net8.0-windows</TargetFramework><ApplicationIcon>res\app.ico</ApplicationIcon></PropertyGroup></Project>""", _root);
        Put(Path.Combine("res", "app.ico"), "ico", _root);

        var icon = Assert.Single(Of(SuggestionKinds.Icon, project));

        Assert.Contains("icon: ./res/app.ico", icon.Yaml);
        Assert.Equal(SuggestionConfidence.High, icon.Confidence);
    }

    [Fact]
    public void Appsettings_json_gets_a_config_edits_note_with_a_real_json_pointer()
    {
        Put("appsettings.json", """{"Logging":{"LogLevel":{"Default":"Information"}},"AllowedHosts":"*"}""");

        var s = Assert.Single(Of(SuggestionKinds.ConfigFile));

        Assert.Equal("configEdits", s.Section);
        Assert.Contains("file: appsettings.json", s.Yaml);
        Assert.Contains("path: /Logging/LogLevel/Default", s.Yaml);
    }

    [Fact]
    public void Exe_config_with_app_settings_gets_an_xml_config_edit()
    {
        Put("Legacy.exe.config", """<configuration><appSettings><add key="Server" value="x"/></appSettings></configuration>""");

        var s = Assert.Single(Of(SuggestionKinds.ConfigFile));

        Assert.Contains("format: xml", s.Yaml);
        Assert.Contains("add[@key='Server']/@value", s.Yaml);
    }

    [Fact]
    public void Unsigned_binaries_suggest_signing_and_signed_ones_do_not()
    {
        Pe("App.exe", signed: false);
        Pe("Lib.dll", signed: true);

        var s = Assert.Single(Of(SuggestionKinds.Signing));

        Assert.Equal(SuggestionConfidence.High, s.Confidence);
        Assert.Contains("1 of 2", s.Reason);
        Assert.Contains("including the main executable", s.Reason);
        Assert.Contains("signFiles: true", s.Yaml);

        Pe("App.exe", signed: true);
        Assert.Empty(Of(SuggestionKinds.Signing));
    }

    [Fact]
    public void Files_rule_is_suggested_only_with_a_yaml_folder_and_leaves_out_pdb_files()
    {
        Put("App.pdb", "x");
        Assert.Empty(Of(SuggestionKinds.Files));

        var s = Assert.Single(Suggest(yamlDir: _root), x => x.Kind == SuggestionKinds.Files);
        Assert.Contains("source: ./publish", s.Yaml);
        Assert.Contains("exclude: \"*.pdb\"", s.Yaml);
    }

    // ---- engine ----------------------------------------------------------------------------------------------

    [Fact]
    public void Missing_publish_folder_gives_an_empty_list_and_a_bad_project_throws()
    {
        Assert.Empty(SuggestionEngine.Suggest(Path.Combine(_root, "nope")));
        Assert.Throws<ProjectInspectionException>(() => SuggestionEngine.Suggest(_publish, Path.Combine(_root, "missing.csproj")));
    }

    [Fact]
    public void Suggestions_are_ordered_by_confidence_and_every_one_has_text_and_a_section()
    {
        Put("Web.runtimeconfig.json", RuntimeConfig("Microsoft.AspNetCore.App", "8.0.0"));
        Pe("Web.exe", PeBuilder.Console);
        Put("appsettings.json", """{"Urls":"http://*:8080"}""");
        Put("EULA.txt", "terms");

        var all = Suggest();

        Assert.NotEmpty(all);
        Assert.Equal(all.Select(s => SuggestionConfidence.Rank(s.Confidence)).Order(), all.Select(s => SuggestionConfidence.Rank(s.Confidence)));
        Assert.All(all, s =>
        {
            Assert.False(string.IsNullOrWhiteSpace(s.Title));
            Assert.False(string.IsNullOrWhiteSpace(s.Reason));
            Assert.False(string.IsNullOrWhiteSpace(s.Yaml));
            Assert.False(string.IsNullOrWhiteSpace(s.Section));
            Assert.DoesNotContain('\u2014', s.Title + s.Reason + s.Yaml);
        });
    }
}
