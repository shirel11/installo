namespace Installo.Updates;

/// <summary>Outcome of a check.</summary>
public enum UpdateStatus
{
    /// <summary>The installed version is the newest (or the feed has the same version).</summary>
    UpToDate,

    /// <summary>The feed has a newer version, or an older one that the feed marks as a rollback.</summary>
    Available,

    /// <summary>The feed has an older version and does not allow a rollback. Nothing will be installed.</summary>
    DowngradeRefused,
}

/// <summary>Result of <see cref="UpdateChecker.CheckAsync"/>.</summary>
/// <param name="Status">What the check found.</param>
/// <param name="CurrentVersion">Installed version.</param>
/// <param name="Feed">The verified feed.</param>
public sealed record UpdateCheckResult(UpdateStatus Status, string CurrentVersion, UpdateFeed Feed)
{
    /// <summary>True when <see cref="Status"/> is <see cref="UpdateStatus.Available"/> and the new version is older than the installed one.</summary>
    public bool IsRollback => Status == UpdateStatus.Available && UpdateVersion.Parse(Feed.Version, "version") < UpdateVersion.Parse(CurrentVersion, "currentVersion");
}

/// <summary>Downloads the feed and its signature over https, verifies the signature and compares versions. Nothing is installed here.</summary>
/// <remarks>Create it with an <see cref="HttpClient"/>; the checker refuses to follow a redirect that leaves https.</remarks>
public sealed class UpdateChecker
{
    private const int MaxSignatureBytes = 4096;
    private readonly HttpClient _http;
    private readonly FeedHistory? _history;
    private readonly TimeProvider _time;

    /// <summary>Creates a checker that does not remember feeds, so it cannot notice an old feed that is served again before it expires.</summary>
    /// <param name="http">Client used for the two downloads. Its handler decides about proxies and test doubles.</param>
    public UpdateChecker(HttpClient http)
        : this(http, null)
    {
    }

    /// <summary>Creates a checker.</summary>
    /// <param name="http">Client used for the two downloads. Its handler decides about proxies and test doubles.</param>
    /// <param name="history">Remembers the highest feed sequence number seen; null accepts any sequence number.</param>
    /// <param name="time">Clock for the expiry check; null uses the system clock.</param>
    public UpdateChecker(HttpClient http, FeedHistory? history, TimeProvider? time = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _history = history;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Checks the feed of a product.</summary>
    /// <param name="config">Updater settings.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <exception cref="UpdateException">A check failed; the message says which one.</exception>
    public async Task<UpdateCheckResult> CheckAsync(UpdaterConfig config, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        var feedUri = SecureUrl.Require(config.FeedUrl, "feedUrl");
        var signatureUri = new UriBuilder(feedUri) { Path = feedUri.AbsolutePath + ".sig" }.Uri;

        var feedBytes = await DownloadAsync(feedUri, UpdateFeed.MaxBytes, cancellationToken).ConfigureAwait(false);
        var signatureBytes = await DownloadAsync(signatureUri, MaxSignatureBytes, cancellationToken).ConfigureAwait(false);
        FeedSignature.Verify(feedBytes, System.Text.Encoding.ASCII.GetString(signatureBytes), config.PublicKey);

        var feed = UpdateFeed.Parse(feedBytes);
        if (!string.Equals(feed.Product, config.Product, StringComparison.OrdinalIgnoreCase))
        {
            throw new UpdateException(UpdateError.ProductMismatch, $"The feed is for '{feed.Product}', not for '{config.Product}'.");
        }

        if (!string.Equals(feed.Channel, config.Channel, StringComparison.OrdinalIgnoreCase))
        {
            throw new UpdateException(UpdateError.ChannelMismatch, $"The feed is for the channel '{feed.Channel}', not '{config.Channel}'.");
        }

        if (config.RequireNumberedFeed && (feed.Sequence is null || feed.Expires is null))
        {
            throw new UpdateException(UpdateError.FeedNotNumbered,
                "The update feed has no 'sequence' or no 'expires', and this product requires both. It is an old feed, or it was made by an old tool: publish it with 'installo feed'. Nothing was installed.");
        }

        if (feed.Expires is { } expires && _time.GetUtcNow() >= expires)
        {
            throw new UpdateException(UpdateError.FeedExpired,
                $"The update feed expired on {expires.UtcDateTime:yyyy-MM-dd HH:mm} UTC. The publisher must publish a new one, or the clock of this computer is wrong. Nothing was installed.");
        }

        _history?.Accept(config, feed);
        var current = UpdateVersion.Parse(config.CurrentVersion, "currentVersion");
        var offered = UpdateVersion.Parse(feed.Version, "version");
        if (feed.MinimumVersion is not null && current < UpdateVersion.Parse(feed.MinimumVersion, "minimumVersion"))
        {
            throw new UpdateException(UpdateError.VersionTooOld,
                $"Version {feed.Version} cannot be installed over {config.CurrentVersion}. Install at least {feed.MinimumVersion} first.");
        }

        var status = offered.CompareTo(current) switch
        {
            > 0 => UpdateStatus.Available,
            0 => UpdateStatus.UpToDate,
            _ => feed.Rollback ? UpdateStatus.Available : UpdateStatus.DowngradeRefused,
        };
        return new UpdateCheckResult(status, config.CurrentVersion, feed);
    }

    private async Task<byte[]> DownloadAsync(Uri uri, int limit, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            var final = response.RequestMessage?.RequestUri ?? uri;
            if (final.Scheme != Uri.UriSchemeHttps)
            {
                throw new UpdateException(UpdateError.InsecureUrl, $"'{uri}' redirected to a URL that is not https. Nothing was installed.");
            }

            response.EnsureSuccessStatusCode();
            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int read;
            while ((read = await body.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > limit)
                {
                    throw new UpdateException(UpdateError.DownloadFailed, $"'{uri}' is larger than the allowed {limit} bytes.");
                }
            }

            return buffer.ToArray();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            throw new UpdateException(UpdateError.DownloadFailed, $"'{uri}' could not be downloaded: {ex.Message}", ex);
        }
    }
}
