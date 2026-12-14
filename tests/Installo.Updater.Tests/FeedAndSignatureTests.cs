using System.Security.Cryptography;
using System.Text;
using Installo.Updates;

namespace Installo.Updater.Tests;

public sealed class FeedAndSignatureTests
{
    private const string Good = """
        {
          "product": "Acme Agent",
          "channel": "stable",
          "version": "1.4.0",
          "msiUrl": "https://example.com/Acme-1.4.0.msi",
          "sha256": "0123456789ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef",
          "releaseNotes": "Faster.",
          "minimumVersion": "1.0.0",
          "futureField": [1, 2, 3]
        }
        """;

    private static UpdateFeed Parse(string json) => UpdateFeed.Parse(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void Parses_a_feed_and_ignores_unknown_fields()
    {
        var feed = Parse(Good);
        Assert.Equal("Acme Agent", feed.Product);
        Assert.Equal("1.4.0", feed.Version);
        Assert.Equal("1.0.0", feed.MinimumVersion);
        Assert.Equal("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", feed.Sha256);
        Assert.False(feed.Rollback);
        Assert.Null(feed.Size);
    }

    [Theory]
    [InlineData("\"product\": \"Acme Agent\",", UpdateError.FeedInvalid)]
    [InlineData("\"sha256\": \"0123456789ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef\",", UpdateError.FeedInvalid)]
    public void Missing_required_field_is_refused(string line, UpdateError expected)
    {
        var ex = Assert.Throws<UpdateException>(() => Parse(Good.Replace(line, "")));
        Assert.Equal(expected, ex.Error);
    }

    [Fact]
    public void Http_msi_url_is_refused()
    {
        var ex = Assert.Throws<UpdateException>(() => Parse(Good.Replace("https://example.com", "http://example.com")));
        Assert.Equal(UpdateError.InsecureUrl, ex.Error);
        Assert.Contains("https", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"sha256\": \"0123456789ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef\"", "\"sha256\": \"abc\"")]
    [InlineData("\"version\": \"1.4.0\"", "\"version\": \"1.4.0-beta\"")]
    [InlineData("\"channel\": \"stable\"", "\"channel\": \"Not Valid\"")]
    public void Wrong_values_are_refused(string old, string replacement) =>
        Assert.Equal(UpdateError.FeedInvalid, Assert.Throws<UpdateException>(() => Parse(Good.Replace(old, replacement))).Error);

    [Fact]
    public void Not_json_is_refused() =>
        Assert.Equal(UpdateError.FeedInvalid, Assert.Throws<UpdateException>(() => Parse("<html>")).Error);

    [Fact]
    public void Written_feed_parses_back_with_all_fields()
    {
        var feed = new UpdateFeed
        {
            Product = "Acme & Co \"Agent\"",
            Channel = "beta",
            Version = "2.0.1",
            MsiUrl = "https://example.com/a.msi?x=1&y=2",
            Sha256 = new string('a', 64),
            Size = 1234,
            ReleaseNotes = "Line 1\nLine 2",
            MinimumVersion = "1.5",
            Rollback = true,
        };
        var bytes = feed.ToJsonBytes();
        Assert.Equal(feed, UpdateFeed.Parse(bytes));
        Assert.Equal(bytes, UpdateFeed.Parse(bytes).ToJsonBytes());
        Assert.DoesNotContain("\u2014", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
    }

    [Fact]
    public void Ecdsa_signature_verifies_and_a_changed_feed_does_not()
    {
        var (pub, priv) = TestKeys.Ec();
        var feed = Encoding.UTF8.GetBytes(Good);
        var signature = FeedSignature.Sign(feed, priv);
        FeedSignature.Verify(feed, signature, pub);
        FeedSignature.Verify(feed, "  " + signature + "\r\n", pub);

        var changed = Encoding.UTF8.GetBytes(Good.Replace("1.4.0", "1.4.1"));
        Assert.Equal(UpdateError.SignatureInvalid, Assert.Throws<UpdateException>(() => FeedSignature.Verify(changed, signature, pub)).Error);
    }

    [Fact]
    public void Rsa_signature_verifies()
    {
        var (pub, priv) = TestKeys.Rsa();
        var feed = Encoding.UTF8.GetBytes(Good);
        FeedSignature.Verify(feed, FeedSignature.Sign(feed, priv), pub);
    }

    [Fact]
    public void Signature_from_another_key_is_refused()
    {
        var feed = Encoding.UTF8.GetBytes(Good);
        var signature = FeedSignature.Sign(feed, TestKeys.Ec().Private);
        var ex = Assert.Throws<UpdateException>(() => FeedSignature.Verify(feed, signature, TestKeys.Ec().Public));
        Assert.Equal(UpdateError.SignatureInvalid, ex.Error);
    }

    [Fact]
    public void A_signature_of_the_wrong_key_type_or_garbage_is_refused()
    {
        var feed = Encoding.UTF8.GetBytes(Good);
        var rsaSignature = FeedSignature.Sign(feed, TestKeys.Rsa().Private);
        Assert.Equal(UpdateError.SignatureInvalid, Assert.Throws<UpdateException>(() => FeedSignature.Verify(feed, rsaSignature, TestKeys.Ec().Public)).Error);
        Assert.Equal(UpdateError.SignatureMissing, Assert.Throws<UpdateException>(() => FeedSignature.Verify(feed, "not base64 !!", TestKeys.Ec().Public)).Error);
        Assert.Equal(UpdateError.SignatureMissing, Assert.Throws<UpdateException>(() => FeedSignature.Verify(feed, "  ", TestKeys.Ec().Public)).Error);
    }

    [Fact]
    public void Private_key_and_weak_keys_are_refused_as_public_key()
    {
        Assert.Equal(UpdateError.KeyInvalid, Assert.Throws<UpdateException>(() => FeedSignature.ValidatePublicKey(TestKeys.Ec().Private)).Error);
        Assert.Equal(UpdateError.KeyInvalid, Assert.Throws<UpdateException>(() => FeedSignature.ValidatePublicKey("nonsense")).Error);
        Assert.Equal(UpdateError.KeyInvalid, Assert.Throws<UpdateException>(() => FeedSignature.ValidatePublicKey(TestKeys.Rsa(1024).Public)).Error);

        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        Assert.Equal(UpdateError.KeyInvalid, Assert.Throws<UpdateException>(() => FeedSignature.ValidatePublicKey(p384.ExportSubjectPublicKeyInfoPem())).Error);
        FeedSignature.ValidatePublicKey(TestKeys.Ec().Public);
        FeedSignature.ValidatePublicKey(TestKeys.Rsa().Public);
    }

    [Theory]
    [InlineData("1.2.3", true)]
    [InlineData("1.2", true)]
    [InlineData("1.2.3.4", true)]
    [InlineData("1", false)]
    [InlineData("1.2.x", false)]
    [InlineData("v1.2.3", false)]
    [InlineData("1.2.3-beta", false)]
    [InlineData("1.70000.0", false)]
    public void Version_parsing(string text, bool valid) => Assert.Equal(valid, UpdateVersion.TryParse(text, out _));

    [Fact]
    public void Config_roundtrips_and_refuses_http_feed()
    {
        var config = new Scenario().Config;
        Assert.Equal(config.FeedUrl, UpdaterConfig.Parse(config.ToJsonBytes()).FeedUrl);
        var http = Encoding.UTF8.GetString(config.ToJsonBytes()).Replace("https://", "http://", StringComparison.Ordinal);
        Assert.Equal(UpdateError.InsecureUrl, Assert.Throws<UpdateException>(() => UpdaterConfig.Parse(Encoding.UTF8.GetBytes(http))).Error);
    }
}
