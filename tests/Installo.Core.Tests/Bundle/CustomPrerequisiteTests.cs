using Installo.Core.Bundle;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Bundle;

public class CustomPrerequisiteParsingTests
{
    private static ParseResult Parse(string prerequisites) =>
        ProjectParser.Parse($"""
            product:
              name: App
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
            files:
              - source: bin
            prerequisites:
            {prerequisites}
            """.ReplaceLineEndings("\n"), Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));

    private static Diagnostic Single(ParseResult r, string code)
    {
        var matches = r.Diagnostics.Where(d => d.Code == code).ToList();
        Assert.True(matches.Count == 1, $"Expected one {code}, got: {string.Join(" | ", r.Diagnostics)}");
        return matches[0];
    }

    [Fact]
    public void Full_example_parses_with_every_rule_kind()
    {
        var r = Parse("""
              - id: dotnet-desktop-10
              - name: Contoso Scanner SDK
                source: deps/ScannerSdk-3.2.exe
                arguments: /S /norestart
                successCodes: [0, 3010]
                rebootCodes: [3010]
                detect:
                  - registry: { key: "HKLM\\SOFTWARE\\Contoso\\ScannerSdk", value: Version, minVersion: "3.2" }
                  - file: { path: "[ProgramFiles64Folder]Contoso\\Scanner\\scan.dll", minVersion: "3.2.0.0" }
                  - msiProduct: { upgradeCode: "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93", minVersion: "3.2" }
                  - service: { name: ContosoScan, state: running }
                optional: false
              - name: Contoso USB driver
                driver: drivers/contoso/contoso.inf
                detect:
                  - driver: { inf: contoso.inf, minVersion: "2.1.0.0" }
            """);
        Assert.DoesNotContain(r.Diagnostics, d => d.Severity == Severity.Error);
        var list = r.Project!.Prerequisites;
        Assert.Equal(3, list.Count);
        var sdk = list[1];
        Assert.Equal("custom-contoso-scanner-sdk", sdk.Id);
        Assert.Equal("exe", sdk.Type);
        Assert.Equal("/S /norestart", sdk.Arguments);
        Assert.Equal([0L, 3010L], sdk.SuccessCodes);
        Assert.False(sdk.DetectAny);
        Assert.Equal(["registryValue", "file", "msiProduct", "service"], sdk.Detect.Select(d => d.Type));
        var reg = sdk.Detect[0];
        Assert.Equal(("HKLM", "SOFTWARE\\Contoso\\ScannerSdk", "Version", "versionAtLeast", "3.2"), (reg.Hive, reg.Key, reg.Value, reg.Op, reg.Data));
        Assert.Equal("[ProgramFiles64Folder]Contoso\\Scanner\\scan.dll", sdk.Detect[1].Path);
        Assert.Equal("{8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93}", sdk.Detect[2].UpgradeCode);
        Assert.Equal("running", sdk.Detect[3].State);
        Assert.Equal("drivers/contoso/contoso.inf", list[2].Driver);
        Assert.Equal("contoso.inf", list[2].Detect[0].Inf);
    }

    [Fact]
    public void Detect_any_and_registry_equals_and_type_from_extension()
    {
        var r = Parse("""
              - name: Tool
                url: https://example.com/tool.msi
                sha256: 0000000000000000000000000000000000000000000000000000000000000000
                detect:
                  any:
                    - registry: { key: "HKCU\\Software\\Tool", value: Installed, equals: "1" }
                    - registry: { key: "HKLM\\Software\\Tool" }
            """);
        Assert.DoesNotContain(r.Diagnostics, d => d.Severity == Severity.Error);
        var p = r.Project!.Prerequisites[0];
        Assert.True(p.DetectAny);
        Assert.Equal("msi", p.Type);
        Assert.Equal(("HKCU", "stringEquals", "1"), (p.Detect[0].Hive, p.Detect[0].Op, p.Detect[0].Data));
        Assert.Equal("exists", p.Detect[1].Op);
        Assert.Equal("", p.Detect[1].Value);
    }

    [Fact]
    public void Catalog_entry_accepts_verifyAfterReboot()
    {
        var p = Parse("  - id: webview2\n    verifyAfterReboot: true").Project!.Prerequisites[0];
        Assert.True(p.VerifyAfterReboot);
        Assert.False(p.IsCustom);
    }

    [Theory]
    [InlineData("  - name: X\n    detect:\n      - file: { path: a }")]                                                       // no source/url/driver
    [InlineData("  - name: X\n    source: a.exe\n    url: https://a/b.exe\n    sha256: " + Hash)]                             // two kinds
    [InlineData("  - name: X\n    url: http://a/b.exe\n    sha256: " + Hash)]                                                  // not https
    [InlineData("  - name: X\n    url: https://a/b.exe\n    sha256: abc")]                                                    // bad hash
    [InlineData("  - name: X\n    source: a.zip")]                                                                              // unknown extension
    [InlineData("  - name: X\n    driver: a.sys")]                                                                              // not an inf
    [InlineData("  - name: X\n    source: a.exe\n    successCodes: [abc]")]                                                   // bad code
    [InlineData("  - name: X\n    source: a.exe\n    type: bat")]                                                              // bad type
    public void Malformed_custom_entries_report_INS1044(string yaml) =>
        Assert.Contains(Parse(yaml).Diagnostics, d => d.Code == "INS1044");

    private const string Hash = "0000000000000000000000000000000000000000000000000000000000000000";

    [Theory]
    [InlineData("registry: { key: \"SOFTWARE\\\\X\", value: V }")]                     // no hive
    [InlineData("registry: { key: \"HKLM\\\\X\", minVersion: \"1.0\" }")]              // minVersion without value
    [InlineData("registry: { key: \"HKLM\\\\X\", value: V, minVersion: \"a\" }")]      // bad version
    [InlineData("registry: { key: \"HKLM\\\\X\", value: V, minVersion: \"1\", equals: \"1\" }")]
    [InlineData("msiProduct: { minVersion: \"1.0\" }")]                                 // neither code
    [InlineData("msiProduct: { productCode: \"{nope}\" }")]
    [InlineData("service: { name: S, state: stopped }")]
    [InlineData("driver: { inf: \"x/y.inf\" }")]                                        // folder in name
    [InlineData("magic: { a: b }")]                                                     // unknown kind
    [InlineData("registry: { key: \"HKLM\\\\X\" }\n        file: { path: a }")]        // two keys in one rule
    public void Malformed_rules_report_INS1045(string rule)
    {
        var r = Parse($"  - name: X\n    source: a.exe\n    detect:\n      - {rule}");
        Assert.Contains(r.Diagnostics, d => d.Code == "INS1045");
    }

    [Fact]
    public void Rules_missing_a_required_field_are_errors()
    {
        foreach (var rule in new[] { "registry: { value: V }", "file: { minVersion: \"1.0\" }" })
        {
            Assert.Contains(Parse($"  - name: X\n    source: a.exe\n    detect:\n      - {rule}").Diagnostics, d => d.Severity == Severity.Error);
        }
    }

    [Fact]
    public void Rule_error_has_a_line_number_and_empty_detect_is_reported()
    {
        var d = Single(Parse("  - name: X\n    source: a.exe\n    detect:\n      - bogus: { a: b }"), "INS1045");
        Assert.Equal(12, d.Location!.Line);
        Assert.Contains("registry, file, msiProduct, service, driver", d.Message);
        Single(Parse("  - name: X\n    source: a.exe\n    detect: []"), "INS1045");
    }

    [Fact]
    public void Duplicate_custom_names_are_reported()
    {
        Single(Parse("  - name: X\n    source: a.exe\n  - name: x\n    source: b.exe"), "INS1041");
    }
}

public class DetectionEvaluatorTests
{
    private sealed class Probe : IDetectionProbe
    {
        public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Keys { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Msi { get; } = [];
        public Dictionary<string, string> Services { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Drivers { get; } = [];

        public string? RegistryValue(string hive, string view, string key, string value) => Values.GetValueOrDefault($"{hive}\\{key}\\{value}");
        public bool RegistryKeyExists(string hive, string view, string key) => Keys.Contains($"{hive}\\{key}");
        public string? FileVersion(string path) => Files.GetValueOrDefault(path);
        public IReadOnlyList<string> MsiProductVersions(string? productCode, string? upgradeCode) => Msi;
        public string? ServiceState(string name) => Services.GetValueOrDefault(name);
        public IReadOnlyList<string> DriverVersions(string inf) => inf == "contoso.inf" ? Drivers : [];
        public bool DotnetShared(string framework, int major, string arch) => framework == "Microsoft.NETCore.App" && major == 8;
        public bool AppxInstalled(string packageFamily) => packageFamily == "Pkg_1";
    }

    private static DetectionRule Reg(string op, string? data) => new("registryValue", Hive: "HKLM", View: "default", Key: "SOFTWARE\\C", Value: "Version", Op: op, Data: data);

    [Theory]
    [InlineData("3.10.0", "3.2", true)]
    [InlineData("3.2", "3.2.0.0", true)]
    [InlineData("3.1.9.9", "3.2", false)]
    [InlineData("v14.30.1", "14.30.0.0", true)]
    [InlineData("2", "10", false)]
    public void Versions_compare_numerically(string actual, string wanted, bool expected) =>
        Assert.Equal(expected, DetectionEvaluator.VersionAtLeast(actual, wanted));

    [Fact]
    public void Registry_rules()
    {
        var p = new Probe();
        p.Values["HKLM\\SOFTWARE\\C\\Version"] = "3.2.1";
        p.Keys.Add("HKLM\\SOFTWARE\\C");
        Assert.True(DetectionEvaluator.Evaluate(Reg("versionAtLeast", "3.2"), p));
        Assert.False(DetectionEvaluator.Evaluate(Reg("versionAtLeast", "3.3"), p));
        Assert.True(DetectionEvaluator.Evaluate(Reg("stringEquals", "3.2.1"), p));
        Assert.True(DetectionEvaluator.Evaluate(Reg("exists", null), p));
        Assert.True(DetectionEvaluator.Evaluate(new DetectionRule("registryValue", Hive: "HKLM", Key: "SOFTWARE\\C", Value: "", Op: "exists"), p));
        Assert.False(DetectionEvaluator.Evaluate(new DetectionRule("registryValue", Hive: "HKLM", Key: "SOFTWARE\\Nope", Value: "", Op: "exists"), p));
        Assert.False(DetectionEvaluator.Evaluate(Reg("versionAtLeast", "1.0") with { Value = "Missing" }, p));
    }

    [Fact]
    public void File_msi_service_and_driver_rules()
    {
        var p = new Probe();
        var file = new DetectionRule("file", Path: "C:\\x.dll", MinVersion: "3.2.0.0");
        Assert.False(DetectionEvaluator.Evaluate(file, p));
        p.Files["C:\\x.dll"] = "3.1.0.0";
        Assert.False(DetectionEvaluator.Evaluate(file, p));
        p.Files["C:\\x.dll"] = "3.2.0.5";
        Assert.True(DetectionEvaluator.Evaluate(file, p));
        p.Files["C:\\x.dll"] = "";
        Assert.False(DetectionEvaluator.Evaluate(file, p));                                   // no version resource cannot satisfy minVersion
        Assert.True(DetectionEvaluator.Evaluate(file with { MinVersion = null }, p));

        var msi = new DetectionRule("msiProduct", UpgradeCode: "{G}", MinVersion: "3.2");
        Assert.False(DetectionEvaluator.Evaluate(msi, p));
        p.Msi.Add("3.1");
        Assert.False(DetectionEvaluator.Evaluate(msi, p));
        p.Msi.Add("3.2.5");
        Assert.True(DetectionEvaluator.Evaluate(msi, p));

        var svc = new DetectionRule("service", ServiceName: "ContosoScan", State: "running");
        Assert.False(DetectionEvaluator.Evaluate(svc, p));
        p.Services["ContosoScan"] = "stopped";
        Assert.False(DetectionEvaluator.Evaluate(svc, p));
        Assert.True(DetectionEvaluator.Evaluate(svc with { State = "exists" }, p));
        p.Services["ContosoScan"] = "running";
        Assert.True(DetectionEvaluator.Evaluate(svc, p));

        var drv = new DetectionRule("driver", Inf: "contoso.inf", MinVersion: "2.1.0.0");
        Assert.False(DetectionEvaluator.Evaluate(drv, p));
        p.Drivers.Add("2.0.0.0");
        Assert.False(DetectionEvaluator.Evaluate(drv, p));
        p.Drivers.Add("2.1.0.0");
        Assert.True(DetectionEvaluator.Evaluate(drv, p));
    }

    [Fact]
    public void Match_all_versus_any_and_empty_rules()
    {
        var p = new Probe();
        p.Keys.Add("HKLM\\SOFTWARE\\C");
        var yes = new DetectionRule("registryValue", Hive: "HKLM", Key: "SOFTWARE\\C", Value: "", Op: "exists");
        var no = yes with { Key = "SOFTWARE\\Nope" };
        Assert.False(DetectionEvaluator.IsInstalled(new DetectionSpec("all", [yes, no]), p));
        Assert.True(DetectionEvaluator.IsInstalled(new DetectionSpec("any", [yes, no]), p));
        Assert.True(DetectionEvaluator.IsInstalled(new DetectionSpec("all", [yes]), p));
        Assert.False(DetectionEvaluator.IsInstalled(new DetectionSpec("all", []), p));
    }

    [Fact]
    public void Catalog_rules_evaluate_against_the_fake()
    {
        var p = new Probe();
        var dotnet8 = PrerequisiteCatalog.Default.Find("dotnet-runtime-8")!.Platforms["x64"].Detection;
        Assert.True(DetectionEvaluator.IsInstalled(dotnet8, p));
        var dotnet9 = PrerequisiteCatalog.Default.Find("dotnet-runtime-9")!.Platforms["x64"].Detection;
        Assert.False(DetectionEvaluator.IsInstalled(dotnet9, p));
    }

    [Fact]
    public void Describe_names_the_failing_rule()
    {
        Assert.Equal("HKLM\\SOFTWARE\\C\\Version >= 3.2", DetectionEvaluator.Describe(Reg("versionAtLeast", "3.2")));
        Assert.Equal("driver contoso.inf >= 2.1.0.0", DetectionEvaluator.Describe(new DetectionRule("driver", Inf: "contoso.inf", MinVersion: "2.1.0.0")));
        Assert.Equal("service S (running)", DetectionEvaluator.Describe(new DetectionRule("service", ServiceName: "S", State: "running")));
    }
}

public class PostInstallVerifierTests
{
    private static readonly long[] Success = [0, 3010, 1641];
    private static readonly long[] Reboot = [3010, 1641];

    [Theory]
    [InlineData(1603, true, true, false, InstallVerdict.InstallFailed)]
    [InlineData(0, true, true, false, InstallVerdict.Verified)]
    [InlineData(0, true, false, false, InstallVerdict.NotDetected)]
    [InlineData(0, true, false, true, InstallVerdict.NotDetected)]              // verifyAfterReboot only helps restart codes
    [InlineData(0, false, false, false, InstallVerdict.Verified)]               // no rules: nothing to verify
    [InlineData(3010, true, false, false, InstallVerdict.NotDetected)]
    [InlineData(3010, true, false, true, InstallVerdict.NotDetectedUntilReboot)]
    [InlineData(1641, true, false, true, InstallVerdict.NotDetectedUntilReboot)]
    [InlineData(3010, true, true, false, InstallVerdict.Verified)]
    public void Judge_decides(long exit, bool rules, bool detected, bool afterReboot, InstallVerdict expected) =>
        Assert.Equal(expected, PostInstallVerifier.Judge(exit, Success, Reboot, rules, detected, afterReboot));

    [Fact]
    public void Dedicated_exit_code_is_outside_the_windows_installer_range() =>
        Assert.True(PostInstallVerifier.VerificationFailedExitCode > 10000);
}
