using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Installo.Core.Build;
using Installo.Core.Build.CustomActions;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Tests.Build;

/// <summary>Fonts and certificates in the built package (rows only; nothing is installed).</summary>
public sealed class FontsAndCertificatesTests : BuildTestBase
{
    private const string Password = "Unique-Pfx-pw 7QZ";

    // ---------------------------------------------------------------- font files made in memory (the reader only needs a name table)

    private static byte[] Face(string fullName, uint tag, int tableBase = 0)
    {
        var name = Encoding.BigEndianUnicode.GetBytes(fullName);
        var table = new byte[18 + name.Length];
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(2), 1);       // one record
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(4), 18);      // string storage offset
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(6), 3);       // Windows
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(8), 1);       // Unicode BMP
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(10), 0x409);  // US English
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(12), 4);      // full name
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(14), (ushort)name.Length);
        name.CopyTo(table, 18);

        var face = new byte[28 + table.Length];
        BinaryPrimitives.WriteUInt32BigEndian(face, tag);
        BinaryPrimitives.WriteUInt16BigEndian(face.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32BigEndian(face.AsSpan(12), 0x6E616D65);   // 'name'
        BinaryPrimitives.WriteUInt32BigEndian(face.AsSpan(20), (uint)(tableBase + 28));
        BinaryPrimitives.WriteUInt32BigEndian(face.AsSpan(24), (uint)table.Length);
        table.CopyTo(face, 28);
        return face;
    }

    private static byte[] Collection(params string[] names)
    {
        var position = 12 + (4 * names.Length);
        var offsets = new List<int>();
        var faces = new List<byte[]>();
        foreach (var name in names)
        {
            var face = Face(name, 0x00010000, position);
            offsets.Add(position);
            faces.Add(face);
            position += face.Length;
        }

        var file = new byte[position];
        BinaryPrimitives.WriteUInt32BigEndian(file, 0x74746366);   // 'ttcf'
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(4), 0x00010000);
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(8), (uint)names.Length);
        for (var i = 0; i < names.Length; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(12 + (4 * i)), (uint)offsets[i]);
            faces[i].CopyTo(file, offsets[i]);
        }

        return file;
    }

    private void WriteFont(string relative, byte[] bytes)
    {
        var path = Path.Combine(Project, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    [Fact]
    public void FontFile_reads_the_full_name_flavor_and_collections()
    {
        var ttf = FontFile.Parse(Face("Acme Sans Regular", 0x00010000), out _)!;
        Assert.Equal("Acme Sans Regular (TrueType)", ttf.RegistryName);
        Assert.Equal("Acme Serif (OpenType)", FontFile.Parse(Face("Acme Serif", 0x4F54544F), out _)!.RegistryName);

        var ttc = FontFile.Parse(Collection("Acme Mono", "Acme Mono Math"), out _)!;
        Assert.Equal("Acme Mono & Acme Mono Math", ttc.Title);
        Assert.True(ttc.IsCollection);

        Assert.Null(FontFile.Parse("this is not a font at all"u8.ToArray(), out var problem));
        Assert.NotEmpty(problem);
    }

    // ---------------------------------------------------------------- fonts

    [Fact]
    public void Per_machine_fonts_use_the_font_table_and_the_fonts_folder()
    {
        WriteFont("fonts/Acme-Regular.ttf", Face("Acme Regular", 0x00010000));
        WriteFont("fonts/Acme-Serif.otf", Face("Acme Serif", 0x4F54544F));
        WriteFont("fonts/Acme-Mono.ttc", Collection("Acme Mono", "Acme Mono Bold"));
        var result = BuildOk(NewProject(p => p with
        {
            Fonts = [new FontSpec("fonts/Acme-Regular.ttf"), new FontSpec("fonts/Acme-Serif.otf"), new FontSpec("fonts/Acme-Mono.ttc")],
        }));
        var msi = result.OutputPath!;

        var fonts = Query(msi, "SELECT `File_`, `FontTitle` FROM `Font`", 2);
        Assert.Equal(3, fonts.Count);
        Assert.Contains(fonts, f => f[0]!.Contains("Acme_Regular") && f[1] is null);
        Assert.Contains(fonts, f => f[0]!.Contains("Acme_Serif") && f[1] == "Acme Serif");
        Assert.Contains(fonts, f => f[0]!.Contains("Acme_Mono") && f[1] == "Acme Mono & Acme Mono Bold");

        Assert.Contains(Query(msi, "SELECT `Directory`, `Directory_Parent` FROM `Directory`", 2), d => d[0] == "FontsFolder");
        var key = fonts.Single(f => f[0]!.Contains("Acme_Regular"))[0]!;
        var file = Query(msi, "SELECT `File`, `Component_` FROM `File`", 2).Single(f => f[0] == key);
        var component = Query(msi, "SELECT `Component`, `Directory_`, `KeyPath` FROM `Component`", 3).Single(c => c[0] == file[1]);
        Assert.Equal(("FontsFolder", key), (component[1], component[2]));

        var sequences = Query(msi, "SELECT `Sequence` FROM `File`", 1).Select(r => int.Parse(r[0]!)).Order().ToList();
        Assert.Equal(Enumerable.Range(1, sequences.Count), sequences);

        var execute = Query(msi, "SELECT `Action` FROM `InstallExecuteSequence`", 1).Select(r => r[0]).ToList();
        Assert.Contains("RegisterFonts", execute);
        Assert.Contains("UnregisterFonts", execute);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity != Severity.Info);
    }

    [Fact]
    public void Without_fonts_the_font_actions_are_not_scheduled()
    {
        var msi = BuildOk(NewProject()).OutputPath!;
        Assert.False(MsiHasTable(msi, "Font"));
        Assert.DoesNotContain(Query(msi, "SELECT `Action` FROM `InstallExecuteSequence`", 1), a => a[0] is "RegisterFonts" or "UnregisterFonts");
    }

    [Fact]
    public void Per_user_fonts_go_to_the_user_font_folder_with_an_hkcu_value()
    {
        WriteFont("fonts/Acme-Regular.ttf", Face("Acme Regular", 0x00010000));
        WriteFont("fonts/Acme-Serif.otf", Face("Acme Serif", 0x4F54544F));
        var msi = BuildOk(NewProject(p => p with
        {
            Scope = InstallScope.PerUser,
            InstallDir = @"[LocalAppDataFolder]\Acme",
            Fonts = [new FontSpec("fonts/Acme-Regular.ttf"), new FontSpec("fonts/Acme-Serif.otf", "Acme Serif Display")],
        })).OutputPath!;

        Assert.False(MsiHasTable(msi, "Font"));
        Assert.DoesNotContain(Query(msi, "SELECT `Action` FROM `InstallExecuteSequence`", 1), a => a[0] is "RegisterFonts" or "UnregisterFonts");

        var values = Query(msi, "SELECT `Registry`, `Root`, `Key`, `Name`, `Value`, `Component_` FROM `Registry`", 6)
            .Where(r => r[2] == @"Software\Microsoft\Windows NT\CurrentVersion\Fonts").ToList();
        Assert.Equal(2, values.Count);
        Assert.All(values, v => Assert.Equal("1", v[1]));
        var regular = values.Single(v => v[3] == "Acme Regular (TrueType)");
        Assert.StartsWith("[#", regular[4]);
        Assert.Single(values, v => v[3] == "Acme Serif Display (OpenType)");

        var component = Query(msi, "SELECT `Component`, `Directory_`, `KeyPath` FROM `Component`", 3).Single(c => c[0] == regular[5]);
        Assert.Equal(regular[0], component[2]);   // the registry value is the key path (ICE38)
        var directories = Query(msi, "SELECT `Directory`, `Directory_Parent`, `DefaultDir` FROM `Directory`", 3);
        Assert.Contains(directories, d => d[0] == component[1] && d[2] == "Fonts");
        Assert.Contains(Query(msi, "SELECT `DirProperty` FROM `RemoveFile`", 1), r => r[0] == component[1]);
    }

    [Fact]
    public void A_wildcard_installs_every_matching_font()
    {
        WriteFont("fonts/b.ttf", Face("Bee", 0x00010000));
        WriteFont("fonts/a.ttf", Face("Aye", 0x00010000));
        WriteFont("fonts/readme.txt", [1]);
        var msi = BuildOk(NewProject(p => p with { Fonts = [new FontSpec("fonts/*.ttf")] })).OutputPath!;
        Assert.Equal(2, Query(msi, "SELECT `File_` FROM `Font`", 1).Count);
    }

    [Fact]
    public void Font_errors()
    {
        WriteFont("fonts/bad.ttf", "not a font"u8.ToArray());
        WriteFont("fonts/Acme.ttf", Face("Acme", 0x00010000));
        WriteFont("other/Acme.ttf", Face("Acme Other", 0x00010000));

        bool Fails(Func<InstalloProject, InstalloProject> change, string code) => Build(NewProject(change)).Diagnostics.Any(d => d.Code == code && d.Severity == Severity.Error);
        Assert.True(Fails(p => p with { Fonts = [new FontSpec("fonts/missing.ttf")] }, FontCertificateCodes.FontFileProblem));
        Assert.True(Fails(p => p with { Fonts = [new FontSpec("nowhere/*.ttf")] }, FontCertificateCodes.FontFileProblem));
        Assert.True(Fails(p => p with { Fonts = [new FontSpec("fonts/bad.ttf")] }, FontCertificateCodes.FontFileProblem));
        Assert.True(Fails(p => p with { Fonts = [new FontSpec("fonts/Acme.ttf"), new FontSpec("other/Acme.ttf")] }, FontCertificateCodes.FontDuplicate));
        Assert.True(Fails(p => p with { Scope = InstallScope.Dual, Fonts = [new FontSpec("fonts/Acme.ttf")] }, FontCertificateCodes.FontScopeNotSupported));
        Assert.True(Fails(p => p with { Fonts = [new FontSpec("fonts/Acme.ttf", Feature: "Nope")] }, BuildCodes.InvalidProduct));
    }

    // ---------------------------------------------------------------- certificates (certificates are made here, nothing is committed)

    private sealed record TestCertificates(string Cer, string Pem, string Pfx, byte[] Der, byte[] PfxBytes);

    private TestCertificates MakeCertificates()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Installo test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var der = certificate.Export(X509ContentType.Cert);
        var pfxBytes = certificate.Export(X509ContentType.Pfx, Password);
        var directory = Path.Combine(Project, "certs");
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory, "test.cer"), der);
        File.WriteAllText(Path.Combine(directory, "test.pem"), certificate.ExportCertificatePem());
        File.WriteAllBytes(Path.Combine(directory, "test.pfx"), pfxBytes);
        return new TestCertificates("certs/test.cer", "certs/test.pem", "certs/test.pfx", der, pfxBytes);
    }

    private static IEnumerable<string> Hidden(string msi) => Properties(msi)["MsiHiddenProperties"].Split(';');

    [NativeCaFact]
    public void A_cer_in_LocalMachine_gets_a_row_a_dedicated_component_and_system_actions()
    {
        var certs = MakeCertificates();
        var result = BuildOk(NewProject(p => p with { Certificates = [new CertificateSpec(certs.Cer, CertificateStore.TrustedPeople)] }));
        var msi = result.OutputPath!;

        var row = Query(msi, "SELECT `Component_`, `Store`, `Kind`, `Name`, `Data`, `PasswordProperty` FROM `InstalloCertificate`", 6).Single();
        Assert.Equal(("TrustedPeople", "Cer", "test.cer", null), (row[1], row[2], row[3], row[5]));
        Assert.Equal(certs.Der, Convert.FromBase64String(row[4]!));
        Assert.False(MsiHasTable(msi, "InstalloUserCertificate"));

        var component = Query(msi, "SELECT `Component`, `KeyPath`, `Attributes` FROM `Component`", 3).Single(c => c[0] == row[0]);
        Assert.Equal("260", component[2]);
        Assert.Contains(Query(msi, "SELECT `Registry`, `Root` FROM `Registry`", 2), r => r[0] == component[1] && r[1] == "2");

        var actions = Query(msi, "SELECT `Action`, `Type`, `Target` FROM `CustomAction`", 3);
        Assert.Contains(actions, a => a[0] == "InstalloCertificateSchedule" && a[1] == "1" && a[2] == "Installo_CertificateSchedule");
        Assert.Contains(actions, a => a[0] == "InstalloCertificateExec" && a[1] == "11265");
        Assert.Contains(actions, a => a[0] == "InstalloCertificateRollback" && a[1] == "11521");
        Assert.DoesNotContain(actions, a => a[0] == "InstalloUserCertificateCommit");
        Assert.Contains("InstalloCertificateExec", Hidden(msi));
        Assert.Contains("InstalloCertificateRollback", Hidden(msi));
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity != Severity.Info);
    }

    [NativeCaFact]
    public void A_pem_file_is_stored_as_the_der_certificate()
    {
        var certs = MakeCertificates();
        var msi = BuildOk(NewProject(p => p with { Certificates = [new CertificateSpec(certs.Pem, CertificateStore.Ca)] })).OutputPath!;
        var row = Query(msi, "SELECT `Store`, `Data` FROM `InstalloCertificate`", 2).Single();
        Assert.Equal("CA", row[0]);
        Assert.Equal(certs.Der, Convert.FromBase64String(row[1]!));
    }

    [NativeCaFact]
    public void A_pfx_stores_no_password_and_hides_the_property()
    {
        var certs = MakeCertificates();
        var result = BuildOk(NewProject(p => p with { Certificates = [new CertificateSpec(certs.Pfx, CertificateStore.My, PasswordProperty: "MY_PFX_PASSWORD")] }));
        var msi = result.OutputPath!;

        var row = Query(msi, "SELECT `Kind`, `Data`, `PasswordProperty` FROM `InstalloCertificate`", 3).Single();
        Assert.Equal(("Pfx", "MY_PFX_PASSWORD"), (row[0], row[2]));
        Assert.Equal(certs.PfxBytes, Convert.FromBase64String(row[1]!));

        var properties = Properties(msi);
        Assert.Contains("MY_PFX_PASSWORD", Hidden(msi));
        Assert.Contains("MY_PFX_PASSWORD", properties["SecureCustomProperties"].Split(';'));
        Assert.False(properties.ContainsKey("MY_PFX_PASSWORD"));
        Assert.Contains(result.Diagnostics, d => d.Code == FontCertificateCodes.CertificatePfxInPackage && d.Severity == Severity.Warning);

        var bytes = File.ReadAllBytes(msi);
        Assert.True(bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(Password)) < 0);
        Assert.True(bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(Password)) < 0);
    }

    [NativeCaFact]
    public void The_default_password_property_is_CERT_PASSWORD()
    {
        var certs = MakeCertificates();
        var msi = BuildOk(NewProject(p => p with { Certificates = [new CertificateSpec(certs.Pfx, CertificateStore.My)] })).OutputPath!;
        Assert.Equal("CERT_PASSWORD", Query(msi, "SELECT `PasswordProperty` FROM `InstalloCertificate`", 1).Single()[0]);
        Assert.Contains("CERT_PASSWORD", Hidden(msi));
    }

    [NativeCaFact]
    public void CurrentUser_uses_the_user_table_impersonated_actions_and_a_user_commit()
    {
        var certs = MakeCertificates();
        var result = BuildOk(NewProject(p => p with
        {
            Scope = InstallScope.PerUser,
            InstallDir = @"[LocalAppDataFolder]\Acme",
            Certificates = [new CertificateSpec(certs.Cer, CertificateStore.TrustedPeople, CertificateLocation.CurrentUser)],
        }));
        var msi = result.OutputPath!;

        Assert.False(MsiHasTable(msi, "InstalloCertificate"));
        var row = Query(msi, "SELECT `Component_` FROM `InstalloUserCertificate`", 1).Single();
        var component = Query(msi, "SELECT `Component`, `KeyPath` FROM `Component`", 2).Single(c => c[0] == row[0]);
        Assert.Contains(Query(msi, "SELECT `Registry`, `Root` FROM `Registry`", 2), r => r[0] == component[1] && r[1] == "1");

        var actions = Query(msi, "SELECT `Action`, `Type`, `Target` FROM `CustomAction`", 3);
        Assert.Contains(actions, a => a[0] == "InstalloUserCertificateExec" && a[1] == "9217");
        Assert.Contains(actions, a => a[0] == "InstalloUserCertificateRollback" && a[1] == "9473");
        Assert.Contains(actions, a => a[0] == "InstalloUserCertificateCommit" && a[1] == "9729" && a[2] == "Installo_UserCertificateCommit");
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity != Severity.Info);
    }

    [NativeCaFact]
    public void CurrentUser_in_a_per_machine_package_warns_and_keeps_an_hklm_key_path()
    {
        var certs = MakeCertificates();
        var result = BuildOk(NewProject(p => p with { Certificates = [new CertificateSpec(certs.Cer, CertificateStore.My, CertificateLocation.CurrentUser)] }));
        Assert.Contains(result.Diagnostics, d => d.Code == FontCertificateCodes.CertificateCurrentUserInMachinePackage);
        var msi = result.OutputPath!;
        var row = Query(msi, "SELECT `Component_` FROM `InstalloUserCertificate`", 1).Single();
        var component = Query(msi, "SELECT `Component`, `KeyPath` FROM `Component`", 2).Single(c => c[0] == row[0]);
        Assert.Contains(Query(msi, "SELECT `Registry`, `Root` FROM `Registry`", 2), r => r[0] == component[1] && r[1] == "2");
    }

    [NativeCaFact]
    public void Root_store_lint_warnings()
    {
        var certs = MakeCertificates();
        Assert.Contains(BuildOk(NewProject(p => p with { Certificates = [new CertificateSpec(certs.Cer, CertificateStore.Root)] })).Diagnostics,
            d => d.Code == FontCertificateCodes.CertificateRootStore && d.Severity == Severity.Warning);

        var user = BuildOk(NewProject(p => p with
        {
            Scope = InstallScope.PerUser,
            InstallDir = @"[LocalAppDataFolder]\Acme",
            Certificates = [new CertificateSpec(certs.Cer, CertificateStore.Root, CertificateLocation.CurrentUser)],
        }));
        Assert.Contains(user.Diagnostics, d => d.Code == FontCertificateCodes.CertificateCurrentUserRoot && d.Severity == Severity.Warning);
        Assert.DoesNotContain(user.Diagnostics, d => d.Code == FontCertificateCodes.CertificateRootStore);
    }

    [NativeCaFact]
    public void LocalMachine_needs_a_per_machine_package()
    {
        var certs = MakeCertificates();
        foreach (var scope in new[] { InstallScope.PerUser, InstallScope.Dual })
        {
            var result = Build(NewProject(p => p with { Scope = scope, InstallDir = @"[LocalAppDataFolder]\Acme", Certificates = [new CertificateSpec(certs.Cer, CertificateStore.Root)] }));
            Assert.False(result.Success);
            Assert.Contains(result.Diagnostics, d => d.Code == FontCertificateCodes.CertificateNeedsPerMachine && d.Severity == Severity.Error);
        }
    }

    [NativeCaFact]
    public void Certificate_errors()
    {
        var certs = MakeCertificates();
        File.WriteAllText(Path.Combine(Project, "certs", "garbage.cer"), "definitely not a certificate");
        File.WriteAllText(Path.Combine(Project, "certs", "garbage.pfx"), "definitely not a pfx");

        bool Fails(Func<InstalloProject, InstalloProject> change, string code) => Build(NewProject(change)).Diagnostics.Any(d => d.Code == code && d.Severity == Severity.Error);
        Assert.True(Fails(p => p with { Certificates = [new CertificateSpec("certs/missing.cer", CertificateStore.My)] }, FontCertificateCodes.CertificateFileProblem));
        Assert.True(Fails(p => p with { Certificates = [new CertificateSpec("certs/garbage.cer", CertificateStore.My)] }, FontCertificateCodes.CertificateFileProblem));
        Assert.True(Fails(p => p with { Certificates = [new CertificateSpec("certs/garbage.pfx", CertificateStore.My)] }, FontCertificateCodes.CertificateFileProblem));
        Assert.True(Fails(p => p with { Certificates = [new CertificateSpec(certs.Cer, CertificateStore.My), new CertificateSpec(certs.Pem, CertificateStore.My)] }, FontCertificateCodes.CertificateDuplicate));
        Assert.True(Fails(p => p with { Certificates = [new CertificateSpec(certs.Cer, CertificateStore.My, Feature: "Nope")] }, BuildCodes.InvalidProduct));
    }

    [NativeCaFact]
    public void The_password_property_must_not_be_a_package_property()
    {
        var certs = MakeCertificates();
        var result = Build(NewProject(p => p with
        {
            Properties = new Dictionary<string, string> { ["CERT_PASSWORD"] = "stored-in-the-msi" },
            Certificates = [new CertificateSpec(certs.Pfx, CertificateStore.My)],
        }));
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Code == FontCertificateCodes.CertificatePasswordPropertyClash);
    }

    [NativeCaFact]
    public void The_build_is_deterministic()
    {
        var certs = MakeCertificates();
        WriteFont("fonts/Acme.ttf", Face("Acme", 0x00010000));
        var project = NewProject(p => p with
        {
            Fonts = [new FontSpec("fonts/Acme.ttf")],
            Certificates = [new CertificateSpec(certs.Cer, CertificateStore.TrustedPeople), new CertificateSpec(certs.Pfx, CertificateStore.My)],
        });
        Assert.Equal(Dump(BuildOk(project, "a.msi").OutputPath!), Dump(BuildOk(project, "b.msi").OutputPath!));
    }
}
