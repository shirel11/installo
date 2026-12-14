using System.Buffers.Binary;
using System.Diagnostics;
using System.Xml.Linq;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Outputs;
using Installo.Core.Outputs.Msix;
using Installo.Core.Parsing;
using Installo.Core.Pipeline;
using Installo.Core.Tests.Build;

namespace Installo.Core.Tests.Outputs;

/// <summary>Skips a test when makeappx.exe from the Windows SDK is not installed.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class MakeAppxFactAttribute : FactAttribute
{
    public MakeAppxFactAttribute()
    {
        if (MakeAppxLocator.Find() is null)
            Skip = "makeappx.exe (Windows SDK) was not found. Install the Windows SDK or set INSTALLO_MAKEAPPX to enable this test.";
    }
}

/// <summary>The MSIX output: manifest, logos, report and packing.</summary>
public sealed class MsixTests : BuildTestBase
{
    private static readonly XNamespace Foundation = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
    private static readonly XNamespace Uap = "http://schemas.microsoft.com/appx/manifest/uap/windows10";
    private static readonly XNamespace Rescap = "http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities";

    private const string NoMakeAppx = @"C:\installo-tests\does-not-exist\makeappx.exe";

    private static readonly MsixSpec Spec = new() { Publisher = "CN=Test Co" };

    private (InstalloProject Project, MsiInfo Info) Built(Func<InstalloProject, InstalloProject>? change = null)
    {
        var project = NewProject(p =>
        {
            var withShortcut = p with
            {
                Shortcuts = [new ShortcutSpec("Test App", "Tool.exe", ShortcutLocation.StartMenu, Description: "Runs the tool")],
                FileAssociations = [new FileAssociationSpec([".tst", ".tsx"], null, "Test document", "Tool.exe")],
                Protocols = [new ProtocolSpec("TestApp", null, "Tool.exe")],
            };
            return change is null ? withShortcut : change(withShortcut);
        });
        var msi = BuildOk(project).OutputPath!;
        return (project, MsiInfo.Read(msi));
    }

    private static XDocument Manifest(string folder) => XDocument.Load(Path.Combine(folder, MsixWriter.LayoutFolderName, "AppxManifest.xml"));

    private static byte[] IcoWithPng(RgbaImage image)
    {
        var png = image.ToPng();
        var ico = new byte[6 + 16 + png.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(2, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(4, 2), 1);
        ico[6] = (byte)(image.Width >= 256 ? 0 : image.Width);
        ico[7] = (byte)(image.Height >= 256 ? 0 : image.Height);
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(12, 2), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(ico.AsSpan(14, 4), (uint)png.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(ico.AsSpan(18, 4), 22);
        png.CopyTo(ico, 22);
        return ico;
    }

    // A 2x2, 24 bit icon image (BMP style) with an AND mask: the top-right pixel is transparent.
    private static byte[] IcoWithBmp24()
    {
        var dib = new byte[40 + 2 * 8 + 2 * 4];
        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(0, 4), 40);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4, 4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8, 4), 4); // height doubled
        BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(12, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(14, 2), 24);
        // Bottom row first (BGR, row padded to 8 bytes): green, blue.
        new byte[] { 0, 255, 0, 255, 0, 0 }.CopyTo(dib, 40);
        // Top row: red, then a transparent pixel.
        new byte[] { 0, 0, 255, 9, 9, 9 }.CopyTo(dib, 48);
        // AND mask, bottom row first: opaque, opaque. Top row: opaque, transparent.
        dib[56] = 0x00;
        dib[60] = 0x40;
        var ico = new byte[22 + dib.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(2, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(4, 2), 1);
        ico[6] = 2;
        ico[7] = 2;
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(12, 2), 24);
        BinaryPrimitives.WriteUInt32LittleEndian(ico.AsSpan(14, 4), (uint)dib.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(ico.AsSpan(18, 4), 22);
        dib.CopyTo(ico, 22);
        return ico;
    }

    private static (int Width, int Height) PngSize(string path)
    {
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, bytes[..4]);
        return ((int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16, 4)), (int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20, 4)));
    }

    [Fact]
    public void Manifest_has_identity_four_part_version_and_one_application_per_shortcut_target()
    {
        var (project, info) = Built();
        var folder = Path.Combine(Root, "outputs");
        var result = MsixWriter.Write(project, info, folder, Spec, makeAppxPath: NoMakeAppx);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);

        var root = Manifest(folder).Root!;
        var identity = root.Element(Foundation + "Identity")!;
        Assert.Equal("TestCo.TestApp", (string?)identity.Attribute("Name"));
        Assert.Equal("CN=Test Co", (string?)identity.Attribute("Publisher"));
        Assert.Equal("1.2.3.0", (string?)identity.Attribute("Version"));
        Assert.Equal("x64", (string?)identity.Attribute("ProcessorArchitecture"));
        Assert.Equal("Test Co", root.Element(Foundation + "Properties")!.Element(Foundation + "PublisherDisplayName")!.Value);

        var device = root.Element(Foundation + "Dependencies")!.Element(Foundation + "TargetDeviceFamily")!;
        Assert.Equal("Windows.Desktop", (string?)device.Attribute("Name"));
        Assert.Equal("10.0.17763.0", (string?)device.Attribute("MinVersion"));

        var app = Assert.Single(root.Element(Foundation + "Applications")!.Elements(Foundation + "Application"));
        Assert.Equal("Tool.exe", (string?)app.Attribute("Executable"));
        Assert.Equal("Windows.FullTrustApplication", (string?)app.Attribute("EntryPoint"));
        var visual = app.Element(Uap + "VisualElements")!;
        Assert.Equal("Test App", (string?)visual.Attribute("DisplayName"));
        Assert.Equal("Runs the tool", (string?)visual.Attribute("Description"));
        Assert.Null(visual.Attribute("AppListEntry"));

        var capability = Assert.Single(root.Element(Foundation + "Capabilities")!.Elements());
        Assert.Equal(Rescap + "Capability", capability.Name);
        Assert.Equal("runFullTrust", (string?)capability.Attribute("Name"));
    }

    [Fact]
    public void Manifest_declares_file_types_and_protocols_and_hides_applications_without_shortcut()
    {
        var (project, info) = Built(p => p with
        {
            Shortcuts = [],
            FileAssociations = [new FileAssociationSpec([".tst", ".tsx"], "Test.Doc", "Test document", "Tool.exe", Verbs: [new ShellVerbSpec("edit", "Edit")])],
        });
        var folder = Path.Combine(Root, "outputs");
        var result = MsixWriter.Write(project, info, folder, Spec, makeAppxPath: NoMakeAppx);
        Assert.Contains(result.Diagnostics, d => d.Code == MsixCodes.HiddenApplication);
        Assert.Contains(result.Diagnostics, d => d.Code == MsixCodes.AssociationDetailsDropped);

        var app = Assert.Single(Manifest(folder).Root!.Descendants(Foundation + "Application"));
        Assert.Equal("none", (string?)app.Element(Uap + "VisualElements")!.Attribute("AppListEntry"));
        var extensions = app.Element(Foundation + "Extensions")!.Elements(Uap + "Extension").ToList();

        var file = extensions.Single(e => (string?)e.Attribute("Category") == "windows.fileTypeAssociation").Element(Uap + "FileTypeAssociation")!;
        Assert.Equal("testdoc", (string?)file.Attribute("Name"));
        Assert.Equal([".tst", ".tsx"], file.Element(Uap + "SupportedFileTypes")!.Elements(Uap + "FileType").Select(e => e.Value).ToArray());
        Assert.Equal("Test document", file.Element(Uap + "DisplayName")!.Value);

        var protocol = extensions.Single(e => (string?)e.Attribute("Category") == "windows.protocol").Element(Uap + "Protocol")!;
        Assert.Equal("testapp", (string?)protocol.Attribute("Name"));
    }

    [Fact]
    public void Settings_override_identity_publisher_capabilities_and_min_version()
    {
        var (project, info) = Built();
        var folder = Path.Combine(Root, "outputs");
        var spec = new MsixSpec
        {
            IdentityName = "Acme.Tool",
            Publisher = "CN=Acme, O=Acme Ltd, C=US",
            PublisherDisplayName = "Acme Ltd",
            Capabilities = ["internetClient", "webcam"],
            MinVersion = "10.0.19041.0",
        };
        MsixWriter.Write(project, info, folder, spec, makeAppxPath: NoMakeAppx);

        var root = Manifest(folder).Root!;
        var identity = root.Element(Foundation + "Identity")!;
        Assert.Equal("Acme.Tool", (string?)identity.Attribute("Name"));
        Assert.Equal("CN=Acme, O=Acme Ltd, C=US", (string?)identity.Attribute("Publisher"));
        Assert.Equal("Acme Ltd", root.Element(Foundation + "Properties")!.Element(Foundation + "PublisherDisplayName")!.Value);
        Assert.Equal("10.0.19041.0", (string?)root.Descendants(Foundation + "TargetDeviceFamily").Single().Attribute("MinVersion"));
        var capabilities = root.Element(Foundation + "Capabilities")!;
        Assert.Equal("internetClient", (string?)capabilities.Element(Foundation + "Capability")!.Attribute("Name"));
        Assert.Equal("runFullTrust", (string?)capabilities.Element(Rescap + "Capability")!.Attribute("Name"));
        Assert.Equal("webcam", (string?)capabilities.Element(Foundation + "DeviceCapability")!.Attribute("Name"));
    }

    [Fact]
    public void Missing_publisher_defaults_to_the_manufacturer_with_a_warning()
    {
        var (project, info) = Built();
        var result = MsixWriter.Write(project, info, Path.Combine(Root, "outputs"), new MsixSpec(), makeAppxPath: NoMakeAppx);
        var warning = Assert.Single(result.Diagnostics, d => d.Code == MsixCodes.PublisherDefaulted);
        Assert.Equal(Severity.Warning, warning.Severity);
        Assert.Equal("CN=Test Co", (string?)Manifest(Path.Combine(Root, "outputs")).Root!.Element(Foundation + "Identity")!.Attribute("Publisher"));
    }

    [Fact]
    public void Layout_has_the_installed_files_but_not_excluded_ones()
    {
        var (project, info) = Built();
        var folder = Path.Combine(Root, "outputs");
        var result = MsixWriter.Write(project, info, folder, Spec, makeAppxPath: NoMakeAppx);
        var layout = Path.Combine(folder, MsixWriter.LayoutFolderName);
        Assert.True(File.Exists(Path.Combine(layout, "Tool.exe")));
        Assert.True(File.Exists(Path.Combine(layout, "readme.txt")));
        Assert.True(File.Exists(Path.Combine(layout, "data", "deep", "inner.txt")));
        Assert.False(File.Exists(Path.Combine(layout, "debug.pdb")));
        Assert.Contains(layout, result.Files);
        Assert.Contains(result.Diagnostics, d => d.Code == MsixCodes.MakeAppxNotFound && d.Severity == Severity.Info);
        Assert.Contains(result.Diagnostics, d => d.Code == MsixCodes.PackageRootLayout);
    }

    [Fact]
    public void Logos_are_scaled_from_the_largest_png_image_of_the_icon()
    {
        File.WriteAllBytes(Path.Combine(Project, "app.ico"), IcoWithPng(RgbaImage.Solid(64, 200, 10, 20)));
        var (project, info) = Built(p => p with { Product = p.Product with { Icon = "app.ico" } });
        var folder = Path.Combine(Root, "outputs");
        var result = MsixWriter.Write(project, info, folder, Spec, makeAppxPath: NoMakeAppx);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == MsixCodes.PlaceholderAssets);

        var assets = Path.Combine(folder, MsixWriter.LayoutFolderName, "Assets");
        Assert.Equal((150, 150), PngSize(Path.Combine(assets, "Square150x150Logo.png")));
        Assert.Equal((44, 44), PngSize(Path.Combine(assets, "Square44x44Logo.png")));
        Assert.Equal((50, 50), PngSize(Path.Combine(assets, "StoreLogo.png")));

        var manifest = Manifest(folder).Root!;
        var visual = manifest.Descendants(Uap + "VisualElements").Single();
        Assert.Equal(@"Assets\Square150x150Logo.png", (string?)visual.Attribute("Square150x150Logo"));
        Assert.Equal(@"Assets\Square44x44Logo.png", (string?)visual.Attribute("Square44x44Logo"));
        Assert.Equal(@"Assets\StoreLogo.png", manifest.Descendants(Foundation + "Logo").Single().Value);
    }

    [Fact]
    public void Icon_reader_scales_png_icons_and_reads_bmp_icons_with_a_mask()
    {
        var png = Path.Combine(Root, "png.ico");
        Directory.CreateDirectory(Root);
        File.WriteAllBytes(png, IcoWithPng(RgbaImage.Solid(32, 200, 10, 20)));
        var scaled = RgbaImage.ReadLargestIcon(png).Scale(10);
        Assert.Equal(10, scaled.Width);
        Assert.Equal(new byte[] { 200, 10, 20, 255 }, scaled.Pixels[..4]);

        var bmp = Path.Combine(Root, "bmp.ico");
        File.WriteAllBytes(bmp, IcoWithBmp24());
        var image = RgbaImage.ReadLargestIcon(bmp);
        Assert.Equal((2, 2), (image.Width, image.Height));
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, image.Pixels[..4]);   // top-left: red
        Assert.Equal(0, image.Pixels[7]);                                 // top-right: transparent
        Assert.Equal(new byte[] { 0, 255, 0, 255 }, image.Pixels[8..12]); // bottom-left: green
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, image.Pixels[12..16]); // bottom-right: blue
    }

    [Fact]
    public void Missing_or_unusable_icons_give_placeholder_logos_and_an_info()
    {
        var (project, info) = Built();
        var none = MsixWriter.Write(project, info, Path.Combine(Root, "none"), Spec, makeAppxPath: NoMakeAppx);
        Assert.Contains(none.Diagnostics, d => d.Code == MsixCodes.PlaceholderAssets && d.Severity == Severity.Info);
        Assert.Equal((150, 150), PngSize(Path.Combine(Root, "none", MsixWriter.LayoutFolderName, "Assets", "Square150x150Logo.png")));

        File.WriteAllText(Path.Combine(Project, "broken.ico"), "not an icon");
        var broken = project with { Product = project.Product with { Icon = "broken.ico" } };
        var bad = MsixWriter.Write(broken, info, Path.Combine(Root, "bad"), Spec, makeAppxPath: NoMakeAppx);
        Assert.Contains(bad.Diagnostics, d => d.Code == MsixCodes.PlaceholderAssets && d.Message.Contains("broken.ico", StringComparison.Ordinal));
    }

    [Fact]
    public void Unsupported_sections_are_reported_in_diagnostics_and_in_the_report_file()
    {
        var (project, info) = Built(p => p with
        {
            Services = [new ServiceSpec("Svc", null, null, "Tool.exe", null, "LocalSystem", null, ServiceStart.Auto, [])],
            Registry = [new RegistrySpec(RegistryRoot.Hklm, @"Software\Acme", "A", "1", RegistryValueType.String)],
            Environment = [new EnvironmentSpec("ACME_HOME", "x", EnvironmentAction.Set)],
            Firewall = [new FirewallSpec("Acme in", Program: "Tool.exe")],
            Features = [new FeatureSpec("Main", "Main", null, true, true)],
        });
        var folder = Path.Combine(Root, "outputs");
        var result = MsixWriter.Write(project, info, folder, Spec, makeAppxPath: NoMakeAppx);

        foreach (var code in new[] { MsixCodes.Services, MsixCodes.Registry, MsixCodes.Environment, MsixCodes.Network })
            Assert.Contains(result.Diagnostics, d => d.Code == code && d.Severity == Severity.Warning);
        Assert.Contains(result.Diagnostics, d => d.Code == MsixCodes.ScopeNotUsed && d.Severity == Severity.Info);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == MsixCodes.Scripts);

        var report = File.ReadAllText(Path.Combine(folder, MsixReport.FileName));
        Assert.Contains("TestCo.TestApp", report, StringComparison.Ordinal);
        Assert.Contains(MsixCodes.Services, report, StringComparison.Ordinal);
        Assert.Contains(MsixCodes.Registry, report, StringComparison.Ordinal);
        Assert.Contains(MsixCodes.Environment, report, StringComparison.Ordinal);
        Assert.Contains(result.Files, f => f.EndsWith(MsixReport.FileName, StringComparison.Ordinal));
        Assert.DoesNotContain('\u2014', report);
        Assert.DoesNotContain('\u2013', report);
    }

    [Fact]
    public void A_clean_project_reports_only_the_scope_and_installer_infos()
    {
        var codes = MsixReport.Unsupported(NewProject()).Select(d => d.Code).ToList();
        Assert.Equal([MsixCodes.ScopeNotUsed, MsixCodes.InstallerBehavior], codes);
    }

    [Fact]
    public void Shortcut_details_that_msix_cannot_keep_are_reported()
    {
        var (project, info) = Built(p => p with
        {
            Shortcuts =
            [
                new ShortcutSpec("Test App", "Tool.exe", ShortcutLocation.StartMenu, Arguments: "--fast"),
                new ShortcutSpec("Test App desktop", "Tool.exe", ShortcutLocation.Desktop),
                new ShortcutSpec("Readme", "readme.txt", ShortcutLocation.StartMenu),
            ],
        });
        var result = MsixWriter.Write(project, info, Path.Combine(Root, "outputs"), Spec, makeAppxPath: NoMakeAppx);
        Assert.Equal(3, result.Diagnostics.Count(d => d.Code == MsixCodes.ShortcutNotConverted));
        Assert.Single(Manifest(Path.Combine(Root, "outputs")).Descendants(Foundation + "Application"));
    }

    [Fact]
    public void A_project_without_an_exe_is_an_error_and_a_project_without_files_asks_for_the_yaml()
    {
        var (project, info) = Built();
        var noExe = project with { Files = [new FileSet("app", "", ["*.exe", "*.pdb"])], Shortcuts = [], FileAssociations = [], Protocols = [] };
        var result = MsixWriter.Write(noExe, info, Path.Combine(Root, "a"), Spec, makeAppxPath: NoMakeAppx);
        Assert.Contains(result.Diagnostics, d => d.Code == MsixCodes.NoExecutable && d.Severity == Severity.Error);

        var minimal = project with { Files = [] };
        var empty = MsixWriter.Write(minimal, info, Path.Combine(Root, "b"), Spec, makeAppxPath: NoMakeAppx);
        Assert.Contains(empty.Diagnostics, d => d.Code == MsixCodes.NoProject && d.Severity == Severity.Error);
    }

    [Fact]
    public void Versions_and_identity_names_follow_the_msix_rules()
    {
        Assert.Equal("1.2.3.0", MsixWriter.FourPartVersion("1.2.3"));
        Assert.Equal("4.0.0.0", MsixWriter.FourPartVersion("4"));
        Assert.Equal("1.2.65535.0", MsixWriter.FourPartVersion("1.2.99999.7"));
        var name = MsixWriter.DefaultIdentityName(new ProductInfo("My App! 2", "Acme, Inc.", new Installo.Core.Ids.MsiVersion(1, 0, 0), UpgradeCode));
        Assert.Equal("AcmeInc.MyApp2", name);
    }

    [Fact]
    public void OutputsWriter_writes_the_msix_when_the_spec_asks_for_it()
    {
        var (project, info) = Built(p => p with { Outputs = new OutputsSpec(Intune: false, Winget: false, Guide: false) { Msix = Spec } });
        var folder = Path.Combine(Root, "all");
        var result = OutputsWriter.Write(project, info.Path, folder, project.Outputs);
        Assert.Contains(result.Files, f => f.EndsWith(MsixReport.FileName, StringComparison.Ordinal));
        Assert.Contains(result.Diagnostics, d => d.Code.StartsWith("INS64", StringComparison.Ordinal));

        var without = OutputsWriter.Write(project, info.Path, Path.Combine(Root, "without"), project.Outputs with { Msix = null });
        Assert.DoesNotContain(without.Diagnostics, d => d.Code.StartsWith("INS64", StringComparison.Ordinal));
    }

    [MakeAppxFact]
    public void Makeappx_packs_a_valid_msix_that_unpacks_again()
    {
        var (project, info) = Built();
        var folder = Path.Combine(Root, "outputs");
        var result = MsixWriter.Write(project, info, folder, Spec);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Contains(result.Diagnostics, d => d.Code == MsixCodes.Unsigned);

        var msix = Path.ChangeExtension(info.Path, ".msix");
        Assert.True(File.Exists(msix));
        Assert.Contains(msix, result.Files);
        Assert.False(Directory.Exists(Path.Combine(folder, MsixWriter.LayoutFolderName)));

        var unpacked = Path.Combine(Root, "unpacked");
        var start = new ProcessStartInfo(MakeAppxLocator.Find()!) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in new[] { "unpack", "/p", msix, "/d", unpacked, "/o" })
            start.ArgumentList.Add(argument);
        using (var process = Process.Start(start)!)
        {
            var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit();
            Assert.True(process.ExitCode == 0, output);
        }

        Assert.True(File.Exists(Path.Combine(unpacked, "AppxManifest.xml")));
        Assert.True(File.Exists(Path.Combine(unpacked, "AppxBlockMap.xml")));
        Assert.True(File.Exists(Path.Combine(unpacked, "Tool.exe")));
        Assert.True(File.Exists(Path.Combine(unpacked, "Assets", "StoreLogo.png")));
    }

    [Fact]
    public void Parser_reads_the_msix_section_and_the_true_shorthand()
    {
        const string head = """
            product:
              name: App
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
            files:
              - source: bin
            outputs:
            """;
        var path = Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml");
        var full = ProjectParser.Parse((head + """

              msix:
                identityName: Acme.Notes
                publisher: CN=Acme Ltd, O=Acme Ltd
                publisherDisplayName: Acme Ltd
                capabilities: [runFullTrust, internetClient]
                minVersion: 10.0.19041.0
            """).ReplaceLineEndings("\n"), path);
        Assert.Empty(full.Diagnostics);
        var msix = full.Project!.Outputs.Msix!;
        Assert.Equal("Acme.Notes", msix.IdentityName);
        Assert.Equal("CN=Acme Ltd, O=Acme Ltd", msix.Publisher);
        Assert.Equal("Acme Ltd", msix.PublisherDisplayName);
        Assert.Equal(["runFullTrust", "internetClient"], msix.Capabilities);
        Assert.Equal("10.0.19041.0", msix.MinVersion);

        var on = ProjectParser.Parse((head + "\n  msix: true\n").ReplaceLineEndings("\n"), path);
        Assert.Empty(on.Diagnostics);
        Assert.NotNull(on.Project!.Outputs.Msix);
        Assert.Null(on.Project.Outputs.Msix!.Publisher);

        var off = ProjectParser.Parse((head + "\n  msix: false\n").ReplaceLineEndings("\n"), path);
        Assert.Null(off.Project!.Outputs.Msix);
    }

    [Theory]
    [InlineData("identityName: A b", ParseCodes.InvalidMsixIdentity)]
    [InlineData("publisher: Acme", ParseCodes.InvalidMsixPublisher)]
    [InlineData("capabilities: [run full]", ParseCodes.InvalidMsixCapability)]
    [InlineData("minVersion: 10.0", ParseCodes.InvalidMsixVersion)]
    public void Parser_rejects_invalid_msix_values(string line, string code)
    {
        var publisher = line.StartsWith("publisher", StringComparison.Ordinal) ? "" : "publisher: CN=Acme";
        var yaml = $"""
            product:
              name: App
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
            files:
              - source: bin
            outputs:
              msix:
                {publisher}
                {line}
            """.ReplaceLineEndings("\n");
        var result = ProjectParser.Parse(yaml, Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));
        Assert.Contains(result.Diagnostics, d => d.Code == code && d.Severity == Severity.Error);
    }
}
