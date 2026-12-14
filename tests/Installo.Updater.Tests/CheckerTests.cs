using Installo.Updates;

namespace Installo.Updater.Tests;

public sealed class CheckerTests
{
    private static Task<UpdateCheckResult> Check(Scenario s) => new UpdateChecker(s.Client).CheckAsync(s.Config);

    [Fact]
    public async Task Newer_version_is_available_and_both_files_are_fetched_over_https()
    {
        using var s = new Scenario();
        var result = await Check(s);
        Assert.Equal(UpdateStatus.Available, result.Status);
        Assert.False(result.IsRollback);
        Assert.Equal("1.1.0", result.Feed.Version);
        Assert.Equal([Scenario.FeedUrl, Scenario.FeedUrl + ".sig"], s.Server.Requests);
    }

    [Fact]
    public async Task Same_version_is_up_to_date()
    {
        using var s = new Scenario(installed: "1.1.0");
        Assert.Equal(UpdateStatus.UpToDate, (await Check(s)).Status);
    }

    [Fact]
    public async Task Older_version_is_a_refused_downgrade()
    {
        using var s = new Scenario(installed: "2.0.0");
        Assert.Equal(UpdateStatus.DowngradeRefused, (await Check(s)).Status);
    }

    [Fact]
    public async Task Rollback_flag_allows_an_older_version()
    {
        using var s = new Scenario(installed: "2.0.0", change: f => f with { Rollback = true });
        var result = await Check(s);
        Assert.Equal(UpdateStatus.Available, result.Status);
        Assert.True(result.IsRollback);
    }

    [Fact]
    public async Task Http_feed_address_is_refused_before_any_request()
    {
        using var s = new Scenario();
        var config = s.Config with { FeedUrl = "http://updates.example.com/acme/feed.json" };
        var ex = await Assert.ThrowsAsync<UpdateException>(() => new UpdateChecker(s.Client).CheckAsync(config));
        Assert.Equal(UpdateError.InsecureUrl, ex.Error);
        Assert.Empty(s.Server.Requests);
    }

    [Fact]
    public async Task Tampered_feed_fails_the_signature()
    {
        using var s = new Scenario();
        var tampered = System.Text.Encoding.UTF8.GetString(s.Server.Responses[Scenario.FeedUrl]).Replace("1.1.0", "9.9.9");
        s.Server.Responses[Scenario.FeedUrl] = System.Text.Encoding.UTF8.GetBytes(tampered);
        var ex = await Assert.ThrowsAsync<UpdateException>(() => Check(s));
        Assert.Equal(UpdateError.SignatureInvalid, ex.Error);
    }

    [Fact]
    public async Task Feed_signed_with_another_key_is_refused()
    {
        using var s = new Scenario(keys: TestKeys.Ec());
        var other = s.Config with { PublicKey = TestKeys.Ec().Public };
        var ex = await Assert.ThrowsAsync<UpdateException>(() => new UpdateChecker(s.Client).CheckAsync(other));
        Assert.Equal(UpdateError.SignatureInvalid, ex.Error);
    }

    [Fact]
    public async Task Missing_signature_file_is_refused()
    {
        using var s = new Scenario();
        s.Server.Responses.Remove(Scenario.FeedUrl + ".sig");
        var ex = await Assert.ThrowsAsync<UpdateException>(() => Check(s));
        Assert.Equal(UpdateError.DownloadFailed, ex.Error);
    }

    [Fact]
    public async Task Other_product_or_channel_is_refused()
    {
        using var s = new Scenario(change: f => f with { Product = "Other Product" });
        Assert.Equal(UpdateError.ProductMismatch, (await Assert.ThrowsAsync<UpdateException>(() => Check(s))).Error);
        using var b = new Scenario(change: f => f with { Channel = "beta" });
        Assert.Equal(UpdateError.ChannelMismatch, (await Assert.ThrowsAsync<UpdateException>(() => Check(b))).Error);
    }

    [Fact]
    public async Task Installed_version_below_the_minimum_is_refused()
    {
        using var s = new Scenario(installed: "1.0.0", change: f => f with { MinimumVersion = "1.0.5" });
        var ex = await Assert.ThrowsAsync<UpdateException>(() => Check(s));
        Assert.Equal(UpdateError.VersionTooOld, ex.Error);
        Assert.Contains("1.0.5", ex.Message, StringComparison.Ordinal);
    }
}
