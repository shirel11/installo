using Installo.Core.Outputs;
using Installo.Updates;

namespace Installo.Core.Authoring;

/// <summary>A problem with the arguments of <see cref="FeedPublisher.Publish"/> that the caller can fix (bad url, key not given or not readable).</summary>
public sealed class FeedRequestException(string message) : Exception(message);

/// <summary>Input of <see cref="FeedPublisher.Publish"/>.</summary>
/// <param name="MsiPath">The built MSI.</param>
/// <param name="Url">The https address where the MSI will be published.</param>
public sealed record FeedRequest(string MsiPath, string? Url)
{
    /// <summary>Name of the environment variable that holds the PEM private key. Exactly one of this and <see cref="KeyFile"/> is required.</summary>
    public string? KeyEnv { get; init; }

    /// <summary>PEM file with the private key.</summary>
    public string? KeyFile { get; init; }

    /// <summary>Product name; default the MSI ProductName.</summary>
    public string? Product { get; init; }

    /// <summary>Channel; default <c>stable</c>.</summary>
    public string? Channel { get; init; }

    /// <summary>Version; default the MSI ProductVersion.</summary>
    public string? Version { get; init; }

    /// <summary>Release notes text.</summary>
    public string? Notes { get; init; }

    /// <summary>File with release notes (wins over <see cref="Notes"/>).</summary>
    public string? NotesFile { get; init; }

    /// <summary>Oldest version that may update straight to this one.</summary>
    public string? MinimumVersion { get; init; }

    /// <summary>Allow the updater to go back to this version.</summary>
    public bool Rollback { get; init; }

    /// <summary>Sequence number; must grow with every feed of the channel and not be above the current time in Unix seconds, which is the default.</summary>
    public long? Sequence { get; init; }

    /// <summary>Time after which updaters refuse the feed. Default: <see cref="FeedPublisher.DefaultLifetime"/> from now.</summary>
    public DateTimeOffset? Expires { get; init; }

    /// <summary>Feed path; default <c>feed.json</c> next to the MSI.</summary>
    public string? Output { get; init; }
}

/// <summary>Outcome of <see cref="FeedPublisher.Publish"/>.</summary>
/// <param name="Feed">The feed that was written.</param>
/// <param name="FeedPath">Path of the feed JSON.</param>
/// <param name="SignaturePath">Path of the detached signature (<c>.sig</c>).</param>
public sealed record FeedResult(UpdateFeed Feed, string FeedPath, string SignaturePath);

/// <summary>
/// Writes the update feed (JSON) for a built MSI and signs it. The SHA-256 and the size come from the MSI; the private key is read from an
/// environment variable or a file and is never stored or returned. Shared by <c>installo feed</c> and the server method <c>installo/feed</c>.
/// </summary>
public static class FeedPublisher
{
    /// <summary>How long a feed is valid when the request does not say. Publish the feed again (same MSI) before it ends.</summary>
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromDays(365);

    /// <summary>Creates the feed and its signature.</summary>
    /// <exception cref="FeedRequestException">The url, the key source or a file is not usable.</exception>
    /// <exception cref="UpdateException">The feed or the key is not valid.</exception>
    public static FeedResult Publish(FeedRequest request)
    {
        var msi = Path.GetFullPath(request.MsiPath);
        if (!File.Exists(msi))
        {
            throw new FeedRequestException($"File not found: {msi}");
        }

        if (!SecureUrl.IsValid(request.Url))
        {
            throw new FeedRequestException("The url must be the https address where the MSI will be published (plain http is refused).");
        }

        if ((request.KeyEnv is null) == (request.KeyFile is null))
        {
            throw new FeedRequestException("Give the private key with exactly one of keyEnv (an environment variable name) and keyFile (a PEM file). The key is never stored.");
        }

        string keyPem;
        if (request.KeyEnv is not null)
        {
            keyPem = Environment.GetEnvironmentVariable(request.KeyEnv) ?? "";
            if (string.IsNullOrWhiteSpace(keyPem))
            {
                throw new FeedRequestException($"The environment variable '{request.KeyEnv}' is not set or is empty.");
            }

            if (!keyPem.Contains('\n') && keyPem.Contains("\\n", StringComparison.Ordinal))
            {
                keyPem = keyPem.Replace("\\n", "\n", StringComparison.Ordinal);
            }
        }
        else
        {
            keyPem = ReadFile(request.KeyFile!, "key file");
        }

        var notes = request.Notes ?? "";
        if (request.NotesFile is not null)
        {
            notes = ReadFile(request.NotesFile, "release notes file");
        }

        var now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()); // whole seconds, as they are written
        if (request.Sequence > now.ToUnixTimeSeconds())
        {
            // Updaters remember it, so every later feed with the default number would be refused.
            throw new FeedRequestException($"The sequence {request.Sequence} is above the current time in Unix seconds ({now.ToUnixTimeSeconds()}), so updaters would refuse later feeds with the default number. Use a lower one, or none.");
        }

        var info = MsiInfo.Read(msi);
        var feed = new UpdateFeed
        {
            Product = request.Product ?? info.ProductName,
            Channel = request.Channel ?? "stable",
            Version = request.Version ?? info.ProductVersion,
            MsiUrl = request.Url!,
            Sha256 = info.Sha256.ToLowerInvariant(),
            Size = info.FileSize,
            ReleaseNotes = notes.Length == 0 ? null : notes.Replace("\r\n", "\n", StringComparison.Ordinal),
            MinimumVersion = request.MinimumVersion,
            Rollback = request.Rollback,
            Sequence = request.Sequence ?? now.ToUnixTimeSeconds(),
            Expires = request.Expires ?? now + DefaultLifetime,
        };

        var json = feed.ToJsonBytes();
        UpdateFeed.Parse(json); // the written feed must pass the same checks as the updater applies
        var signature = FeedSignature.Sign(json, keyPem);

        var output = Path.GetFullPath(request.Output ?? Path.Combine(Path.GetDirectoryName(msi)!, "feed.json"));
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllBytes(output, json);
        File.WriteAllText(output + ".sig", signature + "\n");
        return new FeedResult(feed, output, output + ".sig");
    }

    private static string ReadFile(string path, string what)
    {
        try
        {
            return File.ReadAllText(Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new FeedRequestException($"The {what} could not be read: {ex.Message}");
        }
    }
}
