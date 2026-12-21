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

    // The install folder [ProgramFiles]\[Manufacturer]\[ProductName] of a 64-bit package, as a package folder.
    private const string Vfs = @"VFS\ProgramFilesX64\Test Co\Test App\";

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
        Assert.Equal(Vfs + "Tool.exe", (string?)app.Attribute("Executable"));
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
        Assert.True(File.Exists(Path.Combine(layout, Vfs, "Tool.exe")));
        Assert.True(File.Exists(Path.Combine(layout, Vfs, "readme.txt")));
        Assert.True(File.Exists(Path.Combine(layout, Vfs, "data", "deep", "inner.txt")));
        Assert.False(File.Exists(Path.Combine(layout, Vfs, "debug.pdb")));
        Assert.False(File.Exists(Path.Combine(layout, "Tool.exe")));
        Assert.Contains(layout, result.Files);
        Assert.Contains(result.Diagnostics, d => d.Code == MsixCodes.MakeAppxNotFound && d.Severity == Severity.Info);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == MsixCodes.PackageRootLayout);
    }

    [Fact]
    public void Root_layout_puts_the_files_at_the_package_root()
    {
        var (project, info) = Built();
        var folder = Path.Combine(Root, "outputs");
        var result = MsixWriter.Write(project, info, folder, Spec with { Layout = MsixLayout.Root }, makeAppxPath: NoMakeAppx);
        Assert.True(File.Exists(Path.Combine(folder, MsixWriter.LayoutFolderName, "Tool.exe")));
        Assert.Contains(result.Diagnostics, d => d.Code == MsixCodes.PackageRootLayout);
        var app = Assert.Single(Manifest(folder).Root!.Element(Foundation + "Applications")!.Elements(Foundation + "Application"));
        Assert.Equal("Tool.exe", (string?)app.Attribute("Executable"));
        Assert.Single(app.Descendants(Uap + "FileTypeAssociation"));
    }

    [Theory]
    [InlineData(Platform.X86, InstallScope.PerMachine, InstalloProject.DefaultInstallDir, @"VFS\ProgramFilesX86\Test Co\Test App\")]
    [InlineData(Platform.X64, InstallScope.PerUser, InstalloProject.DefaultInstallDir, @"VFS\Local AppData\Programs\Test Co\Test App\")]
    [InlineData(Platform.X64, InstallScope.PerMachine, @"[CommonAppDataFolder]\Acme", @"VFS\Common AppData\Acme\")]
    [InlineData(Platform.X64, InstallScope.PerMachine, @"[CommonFiles64Folder]\Acme\Shared", @"VFS\ProgramFilesCommonX64\Acme\Shared\")]
    public void Install_folder_maps_to_its_vfs_folder(Platform platform, InstallScope scope, string installDir, string expected) =>
        Assert.Equal(expected, MsixWriter.VfsRoot(NewProject(p => p with { Platform = platform, Scope = scope, InstallDir = installDir })));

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
            Services = [new ServiceSpec("Svc", null, null, "Tool.exe", null, @"ACME\svc", null, ServiceStart.Auto, [])],
            Registry = [new RegistrySpec(RegistryRoot.Hklm, @"System\Acme", "A", "1", RegistryValueType.String)],
            Environment = [new EnvironmentSpec("ACME_HOME", "x", EnvironmentAction.Set)],
            Firewall = [new FirewallSpec("Acme in", Port: "8080")],
            Drivers = [new DriverSpec("Tool.exe")],
            Features = [new FeatureSpec("Main", "Main", null, true, true)],
        });
        var folder = Path.Combine(Root, "outputs");
        var result = MsixWriter.Write(project, info, folder, Spec, makeAppxPath: NoMakeAppx);

        foreach (var code in new[] { MsixCodes.Services, MsixCodes.Registry, MsixCodes.Environment, MsixCodes.Network, MsixCodes.Drivers })
            Assert.Contains(result.Diagnostics, d => d.Code == code && d.Severity == Severity.Warning);
        Assert.Contains(result.Diagnostics, d => d.Code == MsixCodes.ScopeNotUsed && d.Severity == Severity.Info);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code is MsixCodes.Scripts or MsixCodes.Extensions or MsixCodes.RegistryHive);

        var report = File.ReadAllText(Path.Combine(folder, MsixReport.FileName));
        Assert.Contains("TestCo.TestApp", report, StringComparison.Ordinal);
        Assert.Contains(MsixCodes.Services, report, StringComparison.Ordinal);
        Assert.Contains(MsixCodes.Registry, report, StringComparison.Ordinal);
        Assert.Contains(MsixCodes.Environment, report, StringComparison.Ordinal);
        Assert.Contains(MsixCodes.Drivers, report, StringComparison.Ordinal);
        Assert.Contains(result.Files, f => f.EndsWith(MsixReport.FileName, StringComparison.Ordinal));
        Assert.DoesNotContain('\u2014', report);
        Assert.DoesNotContain('\u2013', report);
    }

    [Fact]
    public void Sql_checks_and_steps_are_reported_as_not_run()
    {
        var project = NewProject(p => p with
        {
            Sql = new SqlSpec { Scripts = [new SqlScriptSpec("db") { File = "create.sql" }] },
            Checks = [new CheckSpec(default, "x")],
        });
        var codes = MsixReport.Unsupported(project).Select(d => d.Code).ToList();
        Assert.Contains(MsixCodes.Sql, codes);
        Assert.Contains(MsixCodes.CustomActions, codes);
    }

    // The MSI is built without the machine parts (they need the native custom action DLL); only the MSIX writer sees them.
    private (InstalloProject Project, MsiInfo Info) WithMachineParts(Platform platform = Platform.X64)
    {
        var (project, info) = Built(p => p with { Platform = platform });
        return (AddMachineParts(project), info);
    }

    private static InstalloProject AddMachineParts(InstalloProject project) => project with
    {
        Services =
        [
            new ServiceSpec("AcmeSvc", "Acme", null, "Tool.exe", "-run", "LocalSystem", null, ServiceStart.Auto, []),
            new ServiceSpec("AcmeLow", null, null, "Tool.exe", null, "NetworkService", null, ServiceStart.Manual, []),
        ],
        Com = new ComSpec
        {
            Classes =
            [
                new ComClassSpec(Guid.Parse("11111111-2222-3333-4444-555555555555"), "Tool.exe", ComServerType.LocalServer32, ProgId: "Acme.Tool.1", VersionIndependentProgId: "Acme.Tool"),
                new ComClassSpec(Guid.Parse("21111111-2222-3333-4444-555555555555"), "Tool.exe", ComServerType.InprocServer32, ComThreadingModel.Both),
            ],
        },
        Firewall =
        [
            new FirewallSpec("Acme in", Program: "Tool.exe", Port: "8080,9000-9010", Protocol: "tcp", Profiles: "domain,private"),
            new FirewallSpec("Acme out", Program: "Tool.exe", Direction: "out", Protocol: "any"),
        ],
        Registry =
        [
            new RegistrySpec(RegistryRoot.Hklm, @"Software\Acme", "Mode", "fast", RegistryValueType.String),
            new RegistrySpec(RegistryRoot.Hklm, @"Software\Acme", "Count", "0x10", RegistryValueType.Dword),
            new RegistrySpec(RegistryRoot.Hkcu, @"Software\Acme", "List", "a\nb", RegistryValueType.MultiString),
            new RegistrySpec(RegistryRoot.Hklm, @"Software\Acme", "Path", "[INSTALLDIR]", RegistryValueType.String),
        ],
    };

    [Fact]
    public void Services_com_servers_and_firewall_rules_are_declared_in_the_manifest()
    {
        var (project, info) = WithMachineParts();
        var folder = Path.Combine(Root, "outputs");
        var result = MsixWriter.Write(project, info, folder, Spec, makeAppxPath: NoMakeAppx);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Contains(result.Diagnostics, d => d.Code == MsixCodes.Extensions && d.Severity == Severity.Info);
        Assert.Contains(result.Diagnostics, d => d.Code == MsixCodes.Services && d.Message.Contains("arguments", StringComparison.Ordinal));

        var root = Manifest(folder).Root!;
        var services = root.Descendants(MsixExtensions.Desktop6 + "Service").ToList();
        Assert.Equal(["AcmeSvc", "AcmeLow"], services.Select(e => (string?)e.Attribute("Name")));
        Assert.Equal(["localSystem", "networkService"], services.Select(e => (string?)e.Attribute("StartAccount")));
        Assert.Equal(["auto", "manual"], services.Select(e => (string?)e.Attribute("StartupType")));
        Assert.Equal(Vfs + "Tool.exe", (string?)services[0].Parent!.Attribute("Executable"));
        var capabilities = root.Element(Foundation + "Capabilities")!.Elements(Rescap + "Capability").Select(c => (string?)c.Attribute("Name")).ToList();
        Assert.Contains("packagedServices", capabilities);
        Assert.Contains("localSystemServices", capabilities);
        Assert.Equal(MsixExtensions.ServiceMinVersion, (string?)root.Descendants(Foundation + "TargetDeviceFamily").Single().Attribute("MinVersion"));

        var com = root.Descendants(MsixExtensions.Com + "ComServer").Single();
        Assert.Equal("11111111-2222-3333-4444-555555555555", (string?)com.Element(MsixExtensions.Com + "ExeServer")!.Element(MsixExtensions.Com + "Class")!.Attribute("Id"));
        Assert.Equal("Both", (string?)com.Element(MsixExtensions.Com + "SurrogateServer")!.Element(MsixExtensions.Com + "Class")!.Attribute("ThreadingModel"));
        Assert.Equal(["Acme.Tool.1", "Acme.Tool"], com.Elements(MsixExtensions.Com + "ProgId").Select(e => (string?)e.Attribute("Id")));

        var rules = root.Descendants(MsixExtensions.Desktop2 + "Rule").ToList();
        Assert.Equal(4, rules.Count); // two port ranges in; TCP and UDP out
        Assert.Equal(("9000", "9010", "domainAndPrivate"), ((string?)rules[1].Attribute("LocalPortMin"), (string?)rules[1].Attribute("LocalPortMax"), (string?)rules[1].Attribute("Profile")));
        Assert.Equal(["TCP", "UDP"], rules.Skip(2).Select(r => (string?)r.Attribute("IPProtocol")));

        var ignorable = ((string?)root.Attribute("IgnorableNamespaces"))!.Split(' ');
        Assert.Contains("desktop6", ignorable);
        Assert.Contains("com", ignorable);
    }

    [Fact]
    public void Registry_values_go_into_the_package_hives()
    {
        var (project, info) = WithMachineParts();
        var folder = Path.Combine(Root, "outputs");
        var result = MsixWriter.Write(project, info, folder, Spec, makeAppxPath: NoMakeAppx);
        var layout = Path.Combine(folder, MsixWriter.LayoutFolderName);
        foreach (var hive in new[] { "Registry.dat", "User.dat" })
            Assert.Equal("regf"u8.ToArray(), File.ReadAllBytes(Path.Combine(layout, hive))[..4]);
        Assert.Empty(Directory.GetFiles(layout, "*.LOG*"));
        Assert.Contains(result.Diagnostics, d => d.Code == MsixCodes.RegistryHive && d.Message.StartsWith("3 ", StringComparison.Ordinal));
        Assert.Contains(result.Diagnostics, d => d.Code == MsixCodes.Registry && d.Message.Contains("INSTALLDIR", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(RegistryValueType.Dword, "4294967295", -1)]
    [InlineData(RegistryValueType.Dword, "0x10", 16)]
    [InlineData(RegistryValueType.Qword, "5000000000", 5000000000L)]
    public void Registry_numbers_are_converted(RegistryValueType type, string text, long expected)
    {
        Assert.True(MsixRegistry.TryConvert(new RegistrySpec(RegistryRoot.Hklm, "Software", "N", text, type), out var data, out _));
        Assert.Equal(expected, Convert.ToInt64(data, System.Globalization.CultureInfo.InvariantCulture));
        Assert.False(MsixRegistry.TryConvert(new RegistrySpec(RegistryRoot.Hklm, "Software", "N", "abc", RegistryValueType.Dword), out _, out _));
        Assert.True(MsixRegistry.TryConvert(new RegistrySpec(RegistryRoot.Hklm, "Software", "N", "01 ab-FF", RegistryValueType.Binary), out var bytes, out _));
        Assert.Equal(new byte[] { 1, 0xAB, 0xFF }, bytes);
    }

    [Fact]
    public void App_installer_file_points_to_the_package_and_checks_for_updates()
    {
        var input = new MsixManifestInput("Acme.Notes", "CN=Acme", "Acme", "1.2.3.0", "x64", "Notes", "en-us", "10.0.17763.0", ["runFullTrust"], []);
        var xml = XDocument.Parse(MsixDistribution.AppInstallerXml(new AppInstallerSpec("https://example.test/notes/Notes.appinstaller", HoursBetweenUpdateChecks: 8), input, "Notes 1.msix"));
        XNamespace ns = "http://schemas.microsoft.com/appx/appinstaller/2018";
        Assert.Equal("1.2.3.0", (string?)xml.Root!.Attribute("Version"));
        var main = xml.Root.Element(ns + "MainPackage")!;
        Assert.Equal("https://example.test/notes/Notes%201.msix", (string?)main.Attribute("Uri"));
        Assert.Equal("x64", (string?)main.Attribute("ProcessorArchitecture"));
        Assert.Equal("8", (string?)xml.Root.Descendants(ns + "OnLaunch").Single().Attribute("HoursBetweenUpdateChecks"));

        var bundle = XDocument.Parse(MsixDistribution.AppInstallerXml(new AppInstallerSpec("https://example.test/a.appinstaller", "https://cdn.example.test/a.msixbundle"), input, "a.msixbundle"));
        var mainBundle = bundle.Root!.Element(ns + "MainBundle")!;
        Assert.Equal("https://cdn.example.test/a.msixbundle", (string?)mainBundle.Attribute("Uri"));
        Assert.Null(mainBundle.Attribute("ProcessorArchitecture"));
    }

    [Fact]
    public void A_missing_bundle_package_is_an_error()
    {
        var diagnostics = new List<Diagnostic>();
        var result = MsixDistribution.Bundle(NewProject(), Spec with { Bundle = ["nope.msix"] }, Path.Combine(Root, "a.msix"), "1.0.0.0", NoMakeAppx, diagnostics);
        Assert.Null(result);
        Assert.Contains(diagnostics, d => d.Code == MsixCodes.Bundle && d.Severity == Severity.Error);
    }

    [MakeAppxFact]
    public void Makeappx_accepts_the_extensions_and_bundles_two_architectures_with_an_app_installer()
    {
        var (arm, armInfo) = WithMachineParts(Platform.X86);
        var armFolder = Path.Combine(Root, "x86");
        Assert.DoesNotContain(MsixWriter.Write(arm, armInfo, armFolder, Spec).Diagnostics, d => d.Severity == Severity.Error);
        var armMsix = Path.ChangeExtension(armInfo.Path, ".msix");
        var armCopy = Path.Combine(Root, "other-x86.msix");
        File.Copy(armMsix, armCopy);

        var (project, info) = WithMachineParts();
        var folder = Path.Combine(Root, "outputs");
        var result = MsixWriter.Write(project, info, folder, Spec with { Bundle = [armCopy], AppInstaller = new AppInstallerSpec("https://example.test/app.appinstaller") });
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var bundle = Path.ChangeExtension(info.Path, ".msixbundle");
        Assert.Contains(bundle, result.Files);
        Assert.True(new FileInfo(bundle).Length > 0);
        var installer = Path.ChangeExtension(info.Path, ".appinstaller");
        Assert.Contains(installer, result.Files);
        Assert.Contains("MainBundle", File.ReadAllText(installer), StringComparison.Ordinal);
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
        Assert.True(File.Exists(Path.Combine(unpacked, Vfs, "Tool.exe")));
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
        Assert.Equal(MsixLayout.Vfs, msix.Layout);

        var more = ProjectParser.Parse((head + """

              msix:
                publisher: CN=Acme
                layout: root
                bundle: [arm64/App.msix]
                appInstaller:
                  uri: https://example.test/app.appinstaller
                  hoursBetweenUpdateChecks: 0
            """).ReplaceLineEndings("\n"), path);
        Assert.Empty(more.Diagnostics);
        var extra = more.Project!.Outputs.Msix!;
        Assert.Equal(MsixLayout.Root, extra.Layout);
        Assert.Equal(["arm64/App.msix"], extra.Bundle);
        Assert.Equal(new AppInstallerSpec("https://example.test/app.appinstaller", null, 0), extra.AppInstaller);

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
    [InlineData("appInstaller: { uri: app.appinstaller }", ParseCodes.InvalidAppInstaller)]
    [InlineData("appInstaller: { uri: 'https://a.test/x', hoursBetweenUpdateChecks: 300 }", ParseCodes.InvalidAppInstaller)]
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
