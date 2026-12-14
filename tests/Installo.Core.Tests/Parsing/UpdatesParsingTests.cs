using Installo.Core.Build;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

public class UpdatesParsingTests
{
    private const string Code = "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93";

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

    [Fact]
    public void No_updates_section_means_null() => Assert.Null(Parse("").Project!.Updates);

    [Fact]
    public void Reads_the_section_with_defaults()
    {
        var updates = Parse("""
            updates:
              feed: https://example.com/acme/feed.json
              publicKey: keys/update.pub.pem
            """).Project!.Updates!;
        Assert.Equal("https://example.com/acme/feed.json", updates.Feed);
        Assert.Equal("keys/update.pub.pem", updates.PublicKey);
        Assert.Equal("stable", updates.Channel);
        Assert.True(updates.CheckOnStart);
    }

    [Fact]
    public void Reads_channel_and_check_on_start()
    {
        var updates = Parse("""
            updates:
              feed: https://example.com/feed.json
              publicKey: k.pem
              channel: beta
              checkOnStart: false
            """).Project!.Updates!;
        Assert.Equal("beta", updates.Channel);
        Assert.False(updates.CheckOnStart);
    }

    [Theory]
    [InlineData("http://example.com/feed.json")]
    [InlineData("ftp://example.com/feed.json")]
    [InlineData("example.com/feed.json")]
    [InlineData("https://user:pw@example.com/feed.json")]
    public void Feed_must_be_https(string feed)
    {
        var result = Parse($"updates:\n  feed: {feed}\n  publicKey: k.pem");
        Assert.Contains(result.Diagnostics, d => d.Code == UpdateCodes.InvalidFeed);
        Assert.Null(result.Project?.Updates);
    }

    [Fact]
    public void Invalid_channel_is_an_error() =>
        Assert.Contains(Parse("updates:\n  feed: https://e.com/f.json\n  publicKey: k.pem\n  channel: Beta Channel").Diagnostics, d => d.Code == UpdateCodes.InvalidChannel);

    [Fact]
    public void Feed_and_public_key_are_required()
    {
        var result = Parse("updates:\n  channel: stable");
        Assert.True(result.HasErrors);
        Assert.Null(result.Project?.Updates);
    }

    [Fact]
    public void Unknown_key_is_reported() =>
        Assert.True(Parse("updates:\n  feed: https://e.com/f.json\n  publicKey: k.pem\n  feeed: x").Diagnostics.Count > 0);
}
