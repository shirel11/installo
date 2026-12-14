using Installo.Core.Bundle;
using Installo.Core.Signing;

namespace Installo.Core.Tests.Bundle;

public sealed partial class BundleBuilderTests
{
    [Theory]
    [InlineData("CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US", true)]
    [InlineData("cn=microsoft corporation, O=Microsoft Corporation", true)]
    [InlineData("O=Microsoft Corporation, CN=Microsoft Corporation", true)]            // the order of the parts does not matter
    [InlineData("CN=Microsoft Corporation Evil, O=Microsoft Corporation", false)]       // a name that only starts with it
    [InlineData("CN=Not Microsoft Corporation, O=Microsoft Corporation", false)]        // and one that only contains it
    [InlineData("CN=Evil Ltd, O=\"CN=Microsoft Corporation\"", false)]                  // the text inside another attribute is not the CN
    [InlineData("CN=Evil Ltd, OU=CN=Microsoft Corporation", false)]
    [InlineData("O=Microsoft Corporation", false)]                                      // no CN at all
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("this is not a distinguished name", false)]
    public void Signer_match_is_the_exact_common_name(string? subject, bool expected) =>
        Assert.Equal(expected, BundleBuilder.SignerAccepted(subject, ["Microsoft Corporation"]));

    [Fact]
    public void Signer_match_accepts_any_listed_name()
    {
        Assert.True(BundleBuilder.SignerAccepted("CN=Contoso Ltd, C=US", ["Microsoft Corporation", "Contoso Ltd"]));
        Assert.False(BundleBuilder.SignerAccepted("CN=Contoso Ltd, C=US", []));
        Assert.Equal("Microsoft Corporation", BundleBuilder.CommonName("CN=Microsoft Corporation, O=Microsoft Corporation"));
        Assert.Null(BundleBuilder.CommonName("CN=a+OU=b, O=c")); // a multi valued part is not a plain common name
    }

    [Fact]
    public void Offline_build_rejects_a_signer_whose_name_only_contains_the_accepted_one()
    {
        var result = BundleBuilder.Build(Project("  - webview2"), MakeMsi(), Path.Combine(_dir, "setup.exe"),
            new BundleOptions(MakeStub(), Offline: true, Downloader: new FakeDownloader(),
                SignatureCheck: _ => new SignatureInfo(SignatureStatus.Signed, "CN=Microsoft Corporation Evil, O=Evil", 0)));
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Code == BundleCodes.SignatureRejected);
    }

    [Fact]
    public void Online_manifest_records_the_expected_product_of_unpinned_catalog_downloads()
    {
        var output = Path.Combine(_dir, "setup.exe");
        var result = BundleBuilder.Build(Project("  - webview2\n  - vcredist-2015-2022"), MakeMsi(), output, new BundleOptions(MakeStub()));
        Assert.True(result.Success, string.Join(" | ", result.Diagnostics));
        using var reader = BundleReader.Open(output);
        var manifest = reader.ReadManifest();
        foreach (var p in manifest.Prerequisites)
        {
            Assert.Null(p.Sha256);
            Assert.NotEmpty(p.Signers);
            Assert.False(string.IsNullOrWhiteSpace(p.ExpectedProduct), p.Id);
            Assert.Equal(PrerequisiteCatalog.Default.Find(p.Id)!.ExpectedProduct, p.ExpectedProduct);
        }

        // the native reader (Json.cpp) looks for this exact key
        Assert.Contains("\"expectedProduct\":\"", System.Text.Encoding.UTF8.GetString(manifest.ToJsonBytes()), StringComparison.Ordinal);
    }

    [Fact]
    public void Offline_manifest_keeps_the_product_but_pins_the_hash()
    {
        var output = Path.Combine(_dir, "setup.exe");
        var result = BundleBuilder.Build(Project("  - webview2"), MakeMsi(), output,
            new BundleOptions(MakeStub(), Offline: true, Downloader: new FakeDownloader(), SignatureCheck: SignedByMicrosoft));
        Assert.True(result.Success, string.Join(" | ", result.Diagnostics));
        using var reader = BundleReader.Open(output);
        var p = Assert.Single(reader.ReadManifest().Prerequisites);
        Assert.NotNull(p.Sha256);
        Assert.False(string.IsNullOrWhiteSpace(p.ExpectedProduct));
    }

    [Fact]
    public void Unpinned_catalog_entry_without_expected_product_or_signers_is_refused()
    {
        const string entry = """
            {"schema":1,"entries":[{"id":"evergreen","displayName":"Evergreen","aliases":[],"family":"x","silentArgs":"/q",
            "successExitCodes":[0],"rebootExitCodes":[],"signers":SIGNERS,"requiresAdmin":true,"docs":"https://example.com",
            "urlVerified":true,"detectionVerified":true,"notes":""PRODUCT,
            "platforms":{"x64":{"url":"https://example.com/a.exe","sha256":null,"fileName":"a.exe",
            "detection":{"match":"all","rules":[{"type":"registryValue","hive":"HKLM","key":"SOFTWARE\\X","op":"exists"}]}}}}]}
            """;
        foreach (var (signers, product) in new[] { ("[\"Contoso\"]", ""), ("[]", ",\"expectedProduct\":\"Contoso\""), ("[\"Contoso\"]", ",\"expectedProduct\":\" \"") })
        {
            var catalog = PrerequisiteCatalog.Parse(entry.Replace("SIGNERS", signers, StringComparison.Ordinal).Replace("PRODUCT", product, StringComparison.Ordinal));
            var project = Project("  - webview2") with { Prerequisites = [new Installo.Core.Model.PrerequisiteSpec("evergreen")] };
            var result = BundleBuilder.Build(project, MakeMsi(), Path.Combine(_dir, "setup.exe"), new BundleOptions(MakeStub(), Catalog: catalog));
            Assert.False(result.Success);
            Assert.Contains(result.Diagnostics, d => d.Code == BundleCodes.UnpinnedNotVerifiable);
        }

        var ok = PrerequisiteCatalog.Parse(entry.Replace("SIGNERS", "[\"Contoso\"]", StringComparison.Ordinal).Replace("PRODUCT", ",\"expectedProduct\":\"Contoso\"", StringComparison.Ordinal));
        var good = BundleBuilder.Build(Project("  - webview2") with { Prerequisites = [new Installo.Core.Model.PrerequisiteSpec("evergreen")] }, MakeMsi(),
            Path.Combine(_dir, "setup.exe"), new BundleOptions(MakeStub(), Catalog: ok));
        Assert.True(good.Success, string.Join(" | ", good.Diagnostics));
    }
}
