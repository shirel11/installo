using System.Security.Cryptography;
using System.Text.Json;
using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Outputs;
using Installo.Core.Parsing;
using Installo.Core.Pipeline;
using Installo.Core.Tests.Build;

namespace Installo.Core.Tests.Outputs;

/// <summary>SBOM, PSADT template and answer file outputs.</summary>
public sealed class ExtraOutputsTests : BuildTestBase
{
    private const string DepsJson = """
        {
          "runtimeTarget": { "name": ".NETCoreApp,Version=v10.0" },
          "targets": { ".NETCoreApp,Version=v10.0": {} },
          "libraries": {
            "Tool/1.0.0": { "type": "project", "serviceable": false, "sha512": "" },
            "Newtonsoft.Json/13.0.3": { "type": "package", "serviceable": true, "sha512": "sha512-x", "path": "newtonsoft.json/13.0.3" },
            "Serilog/4.1.0": { "type": "package", "serviceable": true, "sha512": "sha512-y", "path": "serilog/4.1.0" }
          }
        }
        """;

    private (InstalloProject Project, string Msi, MsiInfo Info) Built(Func<InstalloProject, InstalloProject>? change = null)
    {
        File.WriteAllText(Path.Combine(Project, "app", "Tool.deps.json"), DepsJson);
        var project = NewProject(p => change is null ? p : change(p));
        var msi = BuildOk(project).OutputPath!;
        return (project, msi, MsiInfo.Read(msi));
    }

    private static string Sha256(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    [Fact]
    public void CycloneDx_describes_product_files_libraries_and_prerequisites()
    {
        var (project, _, info) = Built(p => p with { Prerequisites = [new PrerequisiteSpec("dotnet-desktop-10")] });
        var result = SbomWriter.Write(project, info, Path.Combine(Root, "sbom"), new SbomOptions());
        Assert.Empty(result.Diagnostics);
        var path = Assert.Single(result.Files);
        Assert.EndsWith("out.cdx.json", path);

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        Assert.Equal("CycloneDX", root.GetProperty("bomFormat").GetString());
        Assert.Equal("1.5", root.GetProperty("specVersion").GetString());
        Assert.Equal("urn:uuid:" + SbomWriter.Serial(info).ToString("D"), root.GetProperty("serialNumber").GetString());
        Assert.False(root.GetProperty("metadata").TryGetProperty("timestamp", out _));

        var product = root.GetProperty("metadata").GetProperty("component");
        Assert.Equal("Test App", product.GetProperty("name").GetString());
        Assert.Equal("1.2.3", product.GetProperty("version").GetString());
        Assert.Equal("Test Co", product.GetProperty("supplier").GetProperty("name").GetString());
        Assert.Equal(info.Sha256.ToLowerInvariant(), product.GetProperty("hashes")[0].GetProperty("content").GetString());

        var components = root.GetProperty("components").EnumerateArray().ToList();
        var files = components.Where(c => c.GetProperty("type").GetString() == "file").ToList();
        Assert.Equal(["data/config.json", "data/deep/inner.txt", "readme.txt", "Tool.deps.json", "Tool.exe"],
            files.Select(f => f.GetProperty("name").GetString()!).ToArray());
        Assert.DoesNotContain(files, f => f.GetProperty("name").GetString()!.EndsWith(".pdb", StringComparison.Ordinal));

        var tool = files.Single(f => f.GetProperty("name").GetString() == "Tool.exe");
        Assert.Equal(Sha256(Path.Combine(Project, "app", "Tool.exe")), tool.GetProperty("hashes")[0].GetProperty("content").GetString());
        Assert.False(string.IsNullOrEmpty(tool.GetProperty("version").GetString()));

        var libraries = components.Where(c => c.GetProperty("type").GetString() == "library").ToList();
        Assert.Equal(["pkg:nuget/Newtonsoft.Json@13.0.3", "pkg:nuget/Serilog@4.1.0"], libraries.Select(l => l.GetProperty("purl").GetString()!).ToArray());

        var prerequisite = components.Single(c => c.GetProperty("bom-ref").GetString()!.StartsWith("prerequisite:", StringComparison.Ordinal));
        Assert.Equal("prerequisite:dotnet-desktop-10", prerequisite.GetProperty("bom-ref").GetString());

        var dependsOn = root.GetProperty("dependencies")[0].GetProperty("dependsOn").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Equal(["prerequisite:dotnet-desktop-10", "pkg:nuget/Newtonsoft.Json@13.0.3", "pkg:nuget/Serilog@4.1.0"], dependsOn);
    }

    [Fact]
    public void Sbom_is_deterministic_and_timestamp_is_opt_in()
    {
        var (project, _, info) = Built();
        var first = File.ReadAllText(Assert.Single(SbomWriter.Write(project, info, Path.Combine(Root, "a"), new SbomOptions()).Files));
        var second = File.ReadAllText(Assert.Single(SbomWriter.Write(project, info, Path.Combine(Root, "b"), new SbomOptions()).Files));
        Assert.Equal(first, second);
        Assert.DoesNotContain('\r', first);
        Assert.DoesNotContain("timestamp", first, StringComparison.Ordinal);

        var stamped = File.ReadAllText(Assert.Single(SbomWriter.Write(project, info, Path.Combine(Root, "c"),
            new SbomOptions(SbomFormat.CycloneDx, DateTimeOffset.FromUnixTimeSeconds(1700000000))).Files));
        Assert.Contains("\"timestamp\": \"2023-11-14T22:13:20Z\"", stamped, StringComparison.Ordinal);
    }

    [Fact]
    public void Spdx_has_checksums_relationships_and_purls()
    {
        var (project, _, info) = Built();
        var result = SbomWriter.Write(project, info, Path.Combine(Root, "spdx"), new SbomOptions(SbomFormat.Spdx));
        var path = Assert.Single(result.Files);
        Assert.EndsWith("out.spdx.json", path);

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        Assert.Equal("SPDX-2.3", root.GetProperty("spdxVersion").GetString());
        Assert.Equal("1970-01-01T00:00:00Z", root.GetProperty("creationInfo").GetProperty("created").GetString());
        Assert.EndsWith(SbomWriter.Serial(info).ToString("D"), root.GetProperty("documentNamespace").GetString());

        var files = root.GetProperty("files").EnumerateArray().ToList();
        Assert.Equal(5, files.Count);
        var tool = files.Single(f => f.GetProperty("fileName").GetString() == "./Tool.exe");
        var checksums = tool.GetProperty("checksums").EnumerateArray().ToDictionary(c => c.GetProperty("algorithm").GetString()!, c => c.GetProperty("checksumValue").GetString()!);
        Assert.Equal(Sha256(Path.Combine(Project, "app", "Tool.exe")), checksums["SHA256"]);
        Assert.Equal(Convert.ToHexString(SHA1.HashData(File.ReadAllBytes(Path.Combine(Project, "app", "Tool.exe")))).ToLowerInvariant(), checksums["SHA1"]);

        var purls = root.GetProperty("packages").EnumerateArray()
            .Where(p => p.TryGetProperty("externalRefs", out _))
            .Select(p => p.GetProperty("externalRefs")[0].GetProperty("referenceLocator").GetString()).ToList();
        Assert.Equal(["pkg:nuget/Newtonsoft.Json@13.0.3", "pkg:nuget/Serilog@4.1.0"], purls);

        var relationships = root.GetProperty("relationships").EnumerateArray().Select(r => r.GetProperty("relationshipType").GetString()).ToList();
        Assert.Equal(1, relationships.Count(r => r == "DESCRIBES"));
        Assert.Equal(5, relationships.Count(r => r == "CONTAINS"));
        Assert.Equal(2, relationships.Count(r => r == "DEPENDS_ON"));
    }

    [Fact]
    public void Sbom_format_both_writes_two_files_and_no_project_files_gives_an_info()
    {
        var (_, msi, info) = Built();
        var minimal = NewProject(p => p with { Files = [] });
        var result = SbomWriter.Write(minimal, info, Path.Combine(Root, "both"), new SbomOptions(SbomFormat.Both));
        Assert.Equal(2, result.Files.Count);
        Assert.Contains(result.Diagnostics, d => d is { Code: ExtraOutputCodes.SbomNoFileList, Severity: Severity.Info });
        using var doc = JsonDocument.Parse(File.ReadAllText(result.Files[0]));
        Assert.DoesNotContain(doc.RootElement.GetProperty("components").EnumerateArray(), c => c.GetProperty("type").GetString() == "file");
        Assert.True(File.Exists(msi));
    }

    [Fact]
    public void Unreadable_deps_json_is_a_warning()
    {
        File.WriteAllText(Path.Combine(Project, "app", "Tool.deps.json"), "{ not json");
        var project = NewProject();
        var info = MsiInfo.Read(BuildOk(project).OutputPath!);
        var result = SbomWriter.Write(project, info, Path.Combine(Root, "bad"), new SbomOptions());
        Assert.Contains(result.Diagnostics, d => d is { Code: ExtraOutputCodes.SbomDepsUnreadable, Severity: Severity.Warning });
    }

    [Fact]
    public void Psadt_template_installs_and_uninstalls_the_msi()
    {
        var (project, msi, info) = Built(p => p with
        {
            Properties = new Dictionary<string, string> { ["ACME_MODE"] = "fast mode" },
            Shortcuts = [new ShortcutSpec("Tool", "Tool.exe", ShortcutLocation.StartMenu)],
        });
        var result = PsadtTemplateWriter.Write(project, info, Path.Combine(Root, "psadt"));
        Assert.Empty(result.Diagnostics);
        Assert.Equal(["Invoke-AppDeployToolkit.ps1", "README.md", "out.msi"], result.Files.Select(f => Path.GetFileName(f)).ToArray());
        Assert.Equal(File.ReadAllBytes(msi), File.ReadAllBytes(Path.Combine(Root, "psadt", "Files", "out.msi")));

        var script = File.ReadAllText(result.Files[0]);
        Assert.DoesNotContain('\r', script);
        Assert.Contains("AppVendor = 'Test Co'", script, StringComparison.Ordinal);
        Assert.Contains("AppName = 'Test App'", script, StringComparison.Ordinal);
        Assert.Contains("AppVersion = '1.2.3'", script, StringComparison.Ordinal);
        Assert.Contains("AppArch = 'x64'", script, StringComparison.Ordinal);
        Assert.Contains("AppProcessesToClose = @('Tool')", script, StringComparison.Ordinal);
        Assert.Contains($"$productCode = '{info.ProductCode}'", script, StringComparison.Ordinal);
        Assert.Contains("$msiFile = 'out.msi'", script, StringComparison.Ordinal);
        Assert.Contains("'ACME_MODE=\"fast mode\"'", script, StringComparison.Ordinal);
        Assert.Contains("Start-ADTMsiProcess @msiParams", script, StringComparison.Ordinal);
        Assert.Contains("Start-ADTMsiProcess -Action Uninstall -ProductCode", script, StringComparison.Ordinal);
        Assert.Contains("Start-ADTMsiProcess -Action Repair", script, StringComparison.Ordinal);
        Assert.Contains(PsadtTemplateWriter.ModuleGuid, script, StringComparison.Ordinal);
        Assert.DoesNotContain("@@", script, StringComparison.Ordinal);

        var readme = File.ReadAllText(result.Files[1]);
        Assert.Contains("-DeploymentType Install -DeployMode Silent", readme, StringComparison.Ordinal);
        Assert.Contains(info.ProductCode, readme, StringComparison.Ordinal);
        Assert.Contains("`ACME_MODE`", readme, StringComparison.Ordinal);
    }

    [Fact]
    public void Public_properties_cover_pages_certificates_and_service_passwords_with_secrets_marked()
    {
        var project = NewProject(p => p with
        {
            Scope = InstallScope.Dual,
            Features = [new FeatureSpec("Main", "Main", null, true, true), new FeatureSpec("Docs", "Docs", null, false, false)],
            Properties = new Dictionary<string, string> { ["ACME_MODE"] = "fast", ["internal"] = "x" },
            Pages =
            [
                new PageSpec("Db", "Database", null, null,
                [
                    new FieldSpec("DB_SERVER", "Server", FieldType.Text, "localhost", true),
                    new FieldSpec("DB_PASSWORD", "Password", FieldType.Password, "never", true),
                    new FieldSpec("DB_PORT", "Port", FieldType.Port, "1433", Hint: "SQL Server port"),
                    new FieldSpec("DB_AUTH", "Authentication", FieldType.Choice, "SQL", Options: ["SQL", "Windows"]),
                ], []),
            ],
            Certificates = [new CertificateSpec("certs/a.pfx", CertificateStore.My), new CertificateSpec("certs/b.cer", CertificateStore.Root)],
            Services = [new ServiceSpec("Svc", null, null, "Tool.exe", null, "DOMAIN\\user", "[SVC_PASSWORD]", ServiceStart.Auto, [])],
        });

        var props = PublicPropertyCatalog.Collect(project).ToDictionary(p => p.Name);
        Assert.Equal(["INSTALLDIR", "ALLUSERS", "ADDLOCAL", "ACME_MODE", "DB_SERVER", "DB_PASSWORD", "DB_PORT", "DB_AUTH", "CERT_PASSWORD", "SVC_PASSWORD"],
            PublicPropertyCatalog.Collect(project).Select(p => p.Name).ToArray());
        Assert.False(props.ContainsKey("internal"));
        Assert.Equal("fast", props["ACME_MODE"].Default);
        Assert.True(props["DB_SERVER"].Required);
        Assert.True(props["DB_PASSWORD"].Secret);
        Assert.Null(props["DB_PASSWORD"].Default);
        Assert.Equal("Port. SQL Server port", props["DB_PORT"].Description);
        Assert.Equal("one of: SQL, Windows", props["DB_AUTH"].Constraint);
        Assert.True(props["CERT_PASSWORD"].Secret);
        Assert.True(props["SVC_PASSWORD"].Secret);
        Assert.Equal("feature ids: Main, Docs, or ALL", props["ADDLOCAL"].Constraint);
    }

    [Fact]
    public void Answer_file_documents_properties_and_never_defaults_secrets()
    {
        var info = new MsiInfo(Path.Combine(Root, "Acme.msi"), "{AAAAAAAA-0000-0000-0000-000000000001}", "2.0.0", "Acme App", "Acme", "{BBBBBBBB-0000-0000-0000-000000000002}",
            "1", "1033", "x64", "{CCCCCCCC-0000-0000-0000-000000000003}", "00", 1, false, false, false);
        PublicProperty[] props =
        [
            new("INSTALLDIR", "path", @"[ProgramFiles]\Acme", "Installation folder.", false, false, null),
            new("DB_SERVER", "text", "localhost", "Server", false, true, null),
            new("DB_PASSWORD", "password", null, "Password", true, true, null),
        ];

        var text = AnswerFileWriter.RenderProperties(info, props);
        Assert.Equal("""
            # Answer file for Acme App 2.0.0 (Acme)
            # Generated by Installo.
            #
            # msiexec does not read response files. Install with the script next to this file, which passes every
            # non-empty value below to msiexec with correct quoting:
            #   Acme-install-with-answers.cmd
            #   powershell -NoProfile -ExecutionPolicy Bypass -File Acme-install-with-answers.ps1 -AnswerFile <this file>
            #
            # The equivalent msiexec command line (add the NAME="value" pairs you need):
            #   msiexec /i "Acme.msi" /qn /norestart /l*v "%TEMP%\Acme-install.log" NAME="value"
            #
            # Format: one NAME=value per line. Lines that start with # are comments. Do not put quotes around values.
            # An empty value is not passed to msiexec, so the package default applies.
            # Secret properties are left empty on purpose and must not be stored in this file. Set an environment variable
            # with the property name before running the script instead.

            # INSTALLDIR
            #   Type: path
            #   Default: [ProgramFiles]\Acme
            #   Installation folder.
            INSTALLDIR=

            # DB_SERVER
            #   Type: text, required
            #   Default: localhost
            #   Server
            DB_SERVER=localhost

            # DB_PASSWORD (secret)
            #   Type: password, required
            #   Default: none (secret, never defaulted)
            #   Password
            #   Leave empty here. Set the environment variable DB_PASSWORD or pass it on the command line.
            DB_PASSWORD=

            """.ReplaceLineEndings("\n"), text);

        var script = AnswerFileWriter.RenderScript(info, props, "Acme-answers.properties");
        Assert.Contains("$secretNames = @('DB_PASSWORD')", script, StringComparison.Ordinal);
        Assert.Contains("""$arguments += ('{0}="{1}"' -f $name, $values[$name].Replace('"', '""'))""", script, StringComparison.Ordinal);
        Assert.DoesNotContain("@@", script, StringComparison.Ordinal);
        Assert.DoesNotContain('\r', script);
    }

    [Fact]
    public void Answer_files_are_written_for_a_built_msi()
    {
        var (project, _, info) = Built(p => p with { Properties = new Dictionary<string, string> { ["ACME_MODE"] = "fast" } });
        var result = AnswerFileWriter.Write(project, info, Path.Combine(Root, "answers"));
        Assert.Equal(["out-answers.properties", "out-install-with-answers.ps1", "out-install-with-answers.cmd"], result.Files.Select(f => Path.GetFileName(f)).ToArray());
        var properties = File.ReadAllText(result.Files[0]);
        Assert.Contains("\nACME_MODE=fast\n", properties, StringComparison.Ordinal);
        Assert.Contains("\nINSTALLDIR=\n", properties, StringComparison.Ordinal);
        var cmd = File.ReadAllText(result.Files[2]);
        Assert.Contains("\r\n", cmd, StringComparison.Ordinal);
        Assert.Contains("-File \"%~dp0out-install-with-answers.ps1\" %*", cmd, StringComparison.Ordinal);
    }

    [Fact]
    public void OutputsWriter_writes_the_enabled_extras_after_the_standard_outputs()
    {
        var (project, msi, _) = Built(p => p with { Outputs = new OutputsSpec(Intune: false, Winget: false, Guide: true) { Sbom = true, SbomFormat = SbomFormat.Both, Psadt = true, Answers = true } });
        var folder = Path.Combine(Root, "all");
        var result = OutputsWriter.Write(project, msi, folder, project.Outputs);
        var names = result.Files.Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/')).ToList();
        Assert.Contains("out-deployment-guide.md", names);
        Assert.Contains("out.cdx.json", names);
        Assert.Contains("out.spdx.json", names);
        Assert.Contains("psadt/Invoke-AppDeployToolkit.ps1", names);
        Assert.Contains("answers/out-answers.properties", names);
        Assert.DoesNotContain(result.Files, f => f.EndsWith(".intunewin", StringComparison.Ordinal));

        var none = OutputsWriter.Write(project, msi, Path.Combine(Root, "none"), new OutputsSpec(Intune: false, Winget: false, Guide: true));
        Assert.Single(none.Files);
    }

    [Fact]
    public void No_generated_text_contains_a_dash_character()
    {
        var (project, _, info) = Built();
        var folder = Path.Combine(Root, "dash");
        ExtraOutputsWriter.Write(project, info, folder, new OutputsSpec { Sbom = true, SbomFormat = SbomFormat.Both, Psadt = true, Answers = true });
        foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".msi", StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain('\u2014', text);
            Assert.DoesNotContain('\u2013', text);
        }
    }

    [Fact]
    public void Parser_reads_the_new_output_keys()
    {
        var yaml = """
            product:
              name: App
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
            files:
              - source: bin
            outputs:
              sbom: true
              sbomFormat: spdx
              psadt: true
              answers: true
            """.ReplaceLineEndings("\n");
        var ok = ProjectParser.Parse(yaml, Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));
        Assert.Empty(ok.Diagnostics);
        Assert.True(ok.Project!.Outputs.Sbom);
        Assert.Equal(SbomFormat.Spdx, ok.Project.Outputs.SbomFormat);
        Assert.True(ok.Project.Outputs.Psadt);
        Assert.True(ok.Project.Outputs.Answers);

        var bad = ProjectParser.Parse(yaml.Replace("spdx", "xml", StringComparison.Ordinal), Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));
        Assert.Contains(bad.Diagnostics, d => d.Code == "INS1005");

        var defaults = ProjectParser.Parse(yaml.Replace("sbom: true", "sbom: false", StringComparison.Ordinal).Replace("  sbomFormat: spdx\n", "", StringComparison.Ordinal),
            Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));
        Assert.Equal(SbomFormat.CycloneDx, defaults.Project!.Outputs.SbomFormat);
        Assert.False(defaults.Project.Outputs.Sbom);
    }
}
