using System.Diagnostics;
using Installo.Core.Bundle;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Bundle;

public sealed class BundleChainTests : IDisposable
{
    private const string ProductCode = "{0A1B2C3D-0000-4000-8000-000000000001}";
    private const string AgentCode = "{0A1B2C3D-0000-4000-8000-000000000002}";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-chain-tests-" + Guid.NewGuid().ToString("N"));

    public BundleChainTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        // A setup.exe that has just exited can stay locked for a moment (seen on the ARM64 runner), so the cleanup retries for 5 seconds.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Delete(_dir, true);
                return;
            }
            catch (Exception e) when (attempt < 20 && e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(250);
            }
        }
    }

    private ParseResult Parse(string bundle) =>
        ProjectParser.Parse($"""
            product:
              name: App
              manufacturer: Acme
              version: 1.2.3
              upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
            files:
              - source: bin
            bundle:
            {bundle}
            """.ReplaceLineEndings("\n"), Path.Combine(_dir, "installo.yaml"));

    // A real (tiny) MSI database with a Property table, so the builder can read its codes.
    private string MakeMsi(string relative, string productCode, string upgradeCode = "{0A1B2C3D-0000-4000-8000-0000000000FF}")
    {
        var path = Path.Combine(_dir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var db = MsiDatabase.Create(path);
        db.Execute("CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` LONGCHAR NOT NULL LOCALIZABLE PRIMARY KEY `Property`)");
        db.Execute("INSERT INTO `Property` (`Property`, `Value`) VALUES (?, ?)", "ProductCode", productCode);
        db.Execute("INSERT INTO `Property` (`Property`, `Value`) VALUES (?, ?)", "UpgradeCode", upgradeCode);
        db.Commit();
        return path;
    }

    [Fact]
    public void Chain_parses_in_order_with_product_last_by_default()
    {
        var r = Parse("""
              chain:
                - name: Contoso Agent
                  source: packages/Agent.msi
                  properties: { AGENT_MODE: server }
                  when: { arch: [x64, arm64], minOsBuild: 19041, property: INSTALL_AGENT=1 }
                  visible: true
                - name: Contoso Tool
                  id: tool
                  url: https://example.com/tool.exe
                  sha256: 0000000000000000000000000000000000000000000000000000000000000000
                  arguments: /S
                  uninstallArguments: /S /uninstall
                  vital: false
            """);
        Assert.DoesNotContain(r.Diagnostics, d => d.Severity == Severity.Error);
        var bundle = r.Project!.Bundle;
        Assert.True(bundle.Enabled); // a chain asks for a setup.exe
        Assert.Equal(["contoso-agent", "tool", "product"], bundle.Chain.Select(c => c.Id));
        var agent = bundle.Chain[0];
        Assert.Equal("msi", agent.Type);
        Assert.True(agent.Visible);
        Assert.True(agent.Vital);
        Assert.Equal("server", Assert.Single(agent.Properties).Value);
        Assert.Equal(["x64", "arm64"], agent.When!.Arch);
        Assert.Equal(19041, agent.When.MinOsBuild);
        Assert.Equal("INSTALL_AGENT=1", agent.When.Property);
        Assert.False(bundle.Chain[1].Vital);
        Assert.Equal("exe", bundle.Chain[1].Type);
        Assert.True(bundle.Chain[2].IsProduct);
    }

    [Fact]
    public void Product_can_be_placed_in_the_middle()
    {
        var r = Parse("""
              chain:
                - name: First
                  source: a.msp
                - product
                - name: Last
                  source: b.exe
            """);
        Assert.DoesNotContain(r.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(["first", "product", "last"], r.Project!.Bundle.Chain.Select(c => c.Id));
        Assert.Equal("msp", r.Project.Bundle.Chain[0].Type);
    }

    [Fact]
    public void Chain_errors_carry_the_line()
    {
        var r = Parse("""
              chain:
                - name: Agent
                  source: agent.msi
                - name: Agent
                  source: other.exe
                - name: Tool
                  url: https://example.com/tool.exe
                - name: Odd
                  source: odd.zip
                - name: Arm
                  source: arm.exe
                  when: { arch: sparc }
                - name: Props
                  source: p.msi
                  properties: { lower: x }
                  uninstallArguments: /x
                - product
                - product
            """);
        void Has(string code, int line, string text) =>
            Assert.True(r.Diagnostics.Any(d => d.Code == code && d.Location?.Line == line && d.Message.Contains(text)),
                $"Expected {code} on line {line} ({text}), got: {string.Join(" | ", r.Diagnostics)}");
        Has(ParseCodes.DuplicateChainPackage, 12, "'agent'");
        Has(ParseCodes.InvalidChainPackage, 15, "sha256");
        Has(ParseCodes.InvalidChainPackage, 17, "package type");
        Has(ParseCodes.InvalidChainPackage, 20, "sparc");
        Has(ParseCodes.InvalidChainPackage, 23, "PUBLIC_NAME");
        Has(ParseCodes.InvalidChainPackage, 24, "uninstallArguments");
        Has(ParseCodes.DuplicateChainPackage, 26, "product");
    }

    [Fact]
    public void Builder_writes_format_2_with_registration_codes_and_payloads()
    {
        var msi = MakeMsi("out/App.msi", ProductCode);
        MakeMsi("packages/Agent.msi", AgentCode);
        File.WriteAllText(Path.Combine(_dir, "packages", "tool.exe"), "tool installer");
        var r = Parse("""
              chain:
                - name: Contoso Agent
                  source: packages/Agent.msi
                  properties: { AGENT_MODE: server }
                - product
                - name: Contoso Tool
                  source: packages/tool.exe
                  arguments: /S
            """);
        var project = r.Project! with { ProjectDirectory = _dir };
        var result = BundleBuilder.Build(project, msi, Path.Combine(_dir, "setup.exe"), new BundleOptions(MakeStub()));
        Assert.True(result.Success, string.Join(" | ", result.Diagnostics));
        Assert.Contains(result.Diagnostics, d => d.Code == BundleCodes.ChainExeWithoutDetect);
        Assert.Contains(result.Diagnostics, d => d.Code == BundleCodes.ChainExeWithoutUninstall);

        using var reader = BundleReader.Open(result.OutputPath!);
        Assert.Empty(reader.VerifyAll());
        var manifest = reader.ReadManifest();
        Assert.Equal(2, manifest.Format);
        var reg = manifest.Registration!;
        Assert.Equal(DeterministicGuid.ToMsiString(BundleBuilder.BundleId(project)), reg.BundleId);
        Assert.Equal(DeterministicGuid.ToMsiString(BundleBuilder.BundleUpgradeCode(project)), reg.UpgradeCode);
        Assert.Equal("1.2.3", reg.Version);
        Assert.Equal("Acme", reg.Publisher);

        var chain = manifest.Chain!;
        Assert.Equal(["contoso-agent", "product", "contoso-tool"], chain.Select(c => c.Id));
        var agent = chain[0];
        Assert.Equal(AgentCode, agent.ProductCode);
        Assert.Equal("msiProduct", Assert.Single(agent.Detection.Rules).Type); // detected by its ProductCode by default
        Assert.Equal(new BundleProperty("AGENT_MODE", "server"), Assert.Single(agent.Properties));
        Assert.NotNull(reader.Find(agent.Payload!));
        Assert.Equal("product", chain[1].Kind);
        Assert.Equal(ProductCode, chain[1].ProductCode);
        Assert.Equal(manifest.Msi.Payload, chain[1].Payload);
        Assert.Equal("chain/contoso-tool/tool.exe", chain[2].Payload);
        Assert.Equal([0L, 3010L, 1641L], chain[2].SuccessExitCodes);
    }

    [Fact]
    public void Bundle_identity_is_stable_and_follows_the_version()
    {
        var a = Parse("  chain: [product]").Project!;
        var b = a with { Product = a.Product with { Version = new MsiVersion(1, 2, 4) } };
        Assert.Equal(BundleBuilder.BundleUpgradeCode(a), BundleBuilder.BundleUpgradeCode(b));
        Assert.NotEqual(BundleBuilder.BundleId(a), BundleBuilder.BundleId(b));
        var pinned = Parse("""
              upgradeCode: 11111111-2222-3333-4444-555555555555
              chain: [product]
            """).Project!;
        Assert.Equal(Guid.Parse("11111111-2222-3333-4444-555555555555"), BundleBuilder.BundleUpgradeCode(pinned));
    }

    [Fact]
    public void Builder_rejects_a_main_msi_without_product_code_and_a_missing_source()
    {
        var project = Parse("""
              chain:
                - name: Gone
                  source: nothing.exe
            """).Project! with { ProjectDirectory = _dir };
        var fake = Path.Combine(_dir, "fake.msi");
        File.WriteAllText(fake, "not an msi");
        var result = BundleBuilder.Build(project, fake, Path.Combine(_dir, "setup.exe"), new BundleOptions(MakeStub()));
        Assert.Contains(result.Diagnostics, d => d.Code == BundleCodes.ChainPackageUnreadable);

        result = BundleBuilder.Build(project, MakeMsi("App.msi", ProductCode), Path.Combine(_dir, "setup.exe"), new BundleOptions(MakeStub()));
        Assert.Contains(result.Diagnostics, d => d.Code == BundleCodes.ChainSourceMissing);
    }

    // The real setup.exe reads the format 2 manifest and lays out every chain payload (nothing is installed).
    [NativeStubFact("x64")]
    public void Native_setup_lays_out_a_chained_bundle()
    {
        var msi = MakeMsi("out/App.msi", ProductCode);
        MakeMsi("packages/Agent.msi", AgentCode);
        var project = Parse("""
              chain:
                - name: Contoso Agent
                  source: packages/Agent.msi
                - product
            """).Project! with { ProjectDirectory = _dir };
        var setup = Path.Combine(_dir, "setup.exe");
        var result = BundleBuilder.Build(project, msi, setup, new BundleOptions(NativeStub.Find("x64")!));
        Assert.True(result.Success, string.Join(" | ", result.Diagnostics));
        var layout = Path.Combine(_dir, "layout");
        var log = Path.Combine(_dir, "layout.log");
        using var process = Process.Start(new ProcessStartInfo(setup, $"/quiet /layout \"{layout}\" /log \"{log}\"") { UseShellExecute = false })!;
        Assert.True(process.WaitForExit(60_000));
        Assert.True(process.ExitCode == 0, File.Exists(log) ? File.ReadAllText(log) : "no log");
        Assert.True(File.Exists(Path.Combine(layout, "App.msi")));
        Assert.True(File.Exists(Path.Combine(layout, "Agent.msi")));
    }

    private string MakeStub()
    {
        var b = new byte[0x200];
        b[0] = (byte)'M';
        b[1] = (byte)'Z';
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(0x3C), 0x40);
        "PE\0\0"u8.CopyTo(b.AsSpan(0x40));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(0x44), 0x8664);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(0x54), 240);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(0x58), 0x20B);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(0x58 + 108), 16);
        var path = Path.Combine(_dir, "stub-" + Guid.NewGuid().ToString("N") + ".exe");
        File.WriteAllBytes(path, b);
        return path;
    }
}
