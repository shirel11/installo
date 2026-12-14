using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

public class FontCertificateSectionsTests
{
    private const string Code = "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93";

    // Header is 7 lines, so the first line of the extra text is line 8.
    private static ParseResult Parse(string extra) =>
        ProjectParser.Parse(($"""
            product:
              name: App
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: {Code}
            files:
              - source: bin
            {extra}
            """).ReplaceLineEndings("\n"), Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));

    private static bool Has(ParseResult r, string code) => r.Diagnostics.Any(d => d.Code == code);

    [Fact]
    public void Fonts_and_certificates_parse()
    {
        var r = Parse("""
            fonts:
              - file: fonts/Inter-Regular.ttf
              - file: fonts/*.otf
              - file: fonts/Bold.ttc
                title: Acme Bold
            certificates:
              - file: certs/root.cer
                store: root
              - file: certs/user.pfx
                store: my
                location: currentUser
                passwordProperty: MY_PFX_PASSWORD
              - file: certs/ca.crt
                store: trustedPeople
              - file: certs/pub.pem
                store: trustedPublisher
              - file: certs/mid.der
                store: ca
            """);
        Assert.Empty(r.Diagnostics);
        var p = r.Project!;
        Assert.Equal(new FontSpec("fonts/Inter-Regular.ttf"), p.Fonts[0]);
        Assert.Equal(new FontSpec("fonts/Bold.ttc", "Acme Bold"), p.Fonts[2]);
        Assert.Equal(new CertificateSpec("certs/root.cer", CertificateStore.Root), p.Certificates[0]);
        Assert.Equal(new CertificateSpec("certs/user.pfx", CertificateStore.My, CertificateLocation.CurrentUser, "MY_PFX_PASSWORD"), p.Certificates[1]);
        Assert.Equal(CertificateLocation.LocalMachine, p.Certificates[2].Location);
        Assert.Equal(
            [CertificateStore.TrustedPeople, CertificateStore.TrustedPublisher, CertificateStore.Ca],
            p.Certificates.Skip(2).Select(c => c.Store));
    }

    [Fact]
    public void Sections_default_to_empty()
    {
        var p = Parse("").Project!;
        Assert.Empty(p.Fonts);
        Assert.Empty(p.Certificates);
    }

    [Fact]
    public void Unknown_keys_get_a_suggestion_and_a_line_number()
    {
        var font = Parse("fonts:\n  - fil: a.ttf").Diagnostics.Single(d => d.Code == ParseCodes.UnknownKey);
        Assert.Equal(9, font.Location!.Line);
        Assert.Contains("file", font.Message);

        var cert = Parse("certificates:\n  - file: a.cer\n    stor: root").Diagnostics.Single(d => d.Code == ParseCodes.UnknownKey);
        Assert.Equal(10, cert.Location!.Line);
        Assert.Contains("store", cert.Message);
    }

    [Fact]
    public void Font_errors()
    {
        var extension = Parse("fonts:\n  - file: a.woff2").Diagnostics.Single(d => d.Code == FontCertificateCodes.FontExtension);
        Assert.Equal(9, extension.Location!.Line);
        Assert.True(Has(Parse("fonts:\n  - title: x"), ParseCodes.MissingField));
        Assert.True(Has(Parse("fonts:\n  - file: a.ttf\n    feature: Nope"), ParseCodes.UnknownFeature));
        Assert.True(Has(Parse("fonts:\n  - file: 'fonts/*'"), FontCertificateCodes.FontExtension));
    }

    [Fact]
    public void Certificate_errors()
    {
        var extension = Parse("certificates:\n  - file: a.txt\n    store: root").Diagnostics.Single(d => d.Code == FontCertificateCodes.CertificateExtension);
        Assert.Equal(9, extension.Location!.Line);
        Assert.True(Has(Parse("certificates:\n  - file: a.cer"), ParseCodes.MissingField));
        var store = Parse("certificates:\n  - file: a.cer\n    store: everyone").Diagnostics.Single(d => d.Code == ParseCodes.InvalidEnum);
        Assert.Contains("trustedPeople", store.Message);
        Assert.True(Has(Parse("certificates:\n  - file: a.cer\n    store: root\n    location: cloud"), ParseCodes.InvalidEnum));
        Assert.True(Has(Parse("certificates:\n  - file: a.cer\n    store: root\n    passwordProperty: X"), FontCertificateCodes.PasswordPropertyNotForCer));
        Assert.True(Has(Parse("certificates:\n  - file: a.pfx\n    store: my\n    passwordProperty: lower_case"), FontCertificateCodes.PasswordPropertyInvalid));
        Assert.True(Has(Parse("certificates:\n  - file: a.cer\n    store: root\n    feature: Nope"), ParseCodes.UnknownFeature));
    }

    [Theory]
    [InlineData("password")]
    [InlineData("pfxPassword")]
    public void A_literal_password_is_refused_and_never_echoed(string key)
    {
        var r = Parse($"certificates:\n  - file: a.pfx\n    store: my\n    {key}: hunter2");
        var d = r.Diagnostics.Single(x => x.Code == ParseCodes.LiteralSecret);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Equal(11, d.Location!.Line);
        Assert.DoesNotContain("hunter2", d.Message);
    }
}
