using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Installo.Updates;

/// <summary>The JSON feed that describes the newest release of a product on one channel. See docs/updates.md.</summary>
public sealed record UpdateFeed
{
    private static readonly Regex ChannelPattern = new("^[a-z0-9][a-z0-9._-]{0,31}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Sha256Pattern = new("^[0-9a-fA-F]{64}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    /// <summary>Largest feed the updater reads, in bytes.</summary>
    public const int MaxBytes = 256 * 1024;

    /// <summary>Product name; must match the installed product.</summary>
    public required string Product { get; init; }

    /// <summary>Channel name (lower case letters, digits, '.', '_' and '-').</summary>
    public required string Channel { get; init; }

    /// <summary>Version of the MSI.</summary>
    public required string Version { get; init; }

    /// <summary>https address of the MSI.</summary>
    public required string MsiUrl { get; init; }

    /// <summary>SHA-256 of the MSI, 64 hex characters.</summary>
    public required string Sha256 { get; init; }

    /// <summary>Size of the MSI in bytes, or null when the feed does not say.</summary>
    public long? Size { get; init; }

    /// <summary>Release notes as plain text, or null.</summary>
    public string? ReleaseNotes { get; init; }

    /// <summary>Lowest installed version that may update to this release directly, or null for any.</summary>
    public string? MinimumVersion { get; init; }

    /// <summary>True when this release is allowed to replace a newer installed version (a rollback).</summary>
    public bool Rollback { get; init; }

    /// <summary>Number that grows with every published feed of a channel, or null in a feed written before sequence numbers existed.</summary>
    public long? Sequence { get; init; }

    /// <summary>Time after which the feed is no longer accepted (whole seconds are written), or null for a feed that does not expire.</summary>
    public DateTimeOffset? Expires { get; init; }

    /// <summary>Parses and checks a feed. Unknown fields are ignored so the format can grow.</summary>
    /// <param name="json">The exact bytes that were signed.</param>
    /// <exception cref="UpdateException">The feed is not valid.</exception>
    public static UpdateFeed Parse(ReadOnlySpan<byte> json)
    {
        if (json.Length is 0 or > MaxBytes)
        {
            throw new UpdateException(UpdateError.FeedInvalid, $"The feed is empty or larger than {MaxBytes} bytes.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json.ToArray(), new JsonDocumentOptions { MaxDepth = 8 });
        }
        catch (JsonException ex)
        {
            throw new UpdateException(UpdateError.FeedInvalid, "The feed is not valid JSON: " + ex.Message, ex);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new UpdateException(UpdateError.FeedInvalid, "The feed must be a JSON object.");
            }

            var feed = new UpdateFeed
            {
                Product = Text(root, "product", true)!,
                Channel = Text(root, "channel", true)!,
                Version = Text(root, "version", true)!,
                MsiUrl = Text(root, "msiUrl", true)!,
                Sha256 = Text(root, "sha256", true)!.ToLowerInvariant(),
                ReleaseNotes = Text(root, "releaseNotes", false),
                MinimumVersion = Text(root, "minimumVersion", false),
                Size = Number(root, "size"),
                Rollback = Flag(root, "rollback"),
                Sequence = Number(root, "sequence"),
                Expires = Time(root, "expires"),
            };

            if (!ChannelPattern.IsMatch(feed.Channel))
            {
                throw new UpdateException(UpdateError.FeedInvalid, $"'channel' must be lower case letters, digits, '.', '_' or '-' (at most 32 characters), not '{feed.Channel}'.");
            }

            UpdateVersion.Parse(feed.Version, "version");
            if (feed.MinimumVersion is not null)
            {
                UpdateVersion.Parse(feed.MinimumVersion, "minimumVersion");
            }

            SecureUrl.Require(feed.MsiUrl, "msiUrl");
            if (!Sha256Pattern.IsMatch(feed.Sha256))
            {
                throw new UpdateException(UpdateError.FeedInvalid, "'sha256' must be 64 hex characters.");
            }

            return feed;
        }
    }

    /// <summary>Writes the feed as indented JSON in a fixed field order. Sign exactly these bytes and publish exactly these bytes.</summary>
    public byte[] ToJsonBytes()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteString("product", Product);
            writer.WriteString("channel", Channel);
            writer.WriteString("version", Version);
            writer.WriteString("msiUrl", MsiUrl);
            writer.WriteString("sha256", Sha256);
            if (Size is { } size)
            {
                writer.WriteNumber("size", size);
            }

            writer.WriteString("releaseNotes", ReleaseNotes ?? "");
            if (MinimumVersion is not null)
            {
                writer.WriteString("minimumVersion", MinimumVersion);
            }

            if (Rollback)
            {
                writer.WriteBoolean("rollback", true);
            }

            if (Sequence is { } sequence)
            {
                writer.WriteNumber("sequence", sequence);
            }

            if (Expires is { } expires)
            {
                writer.WriteString("expires", expires.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture));
            }

            writer.WriteEndObject();
        }

        return [.. stream.ToArray(), .. Encoding.UTF8.GetBytes("\n")];
    }

    private static string? Text(JsonElement root, string name, bool required)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return required ? throw new UpdateException(UpdateError.FeedInvalid, $"The feed has no '{name}'.") : null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw new UpdateException(UpdateError.FeedInvalid, $"'{name}' in the feed must be a string.");
        }

        var text = value.GetString()!;
        if (required && string.IsNullOrWhiteSpace(text))
        {
            throw new UpdateException(UpdateError.FeedInvalid, $"'{name}' in the feed is empty.");
        }

        return text.Length == 0 && !required ? null : text;
    }

    private static long? Number(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) && number > 0
            ? number
            : throw new UpdateException(UpdateError.FeedInvalid, $"'{name}' in the feed must be a positive whole number.");
    }

    private static DateTimeOffset? Time(JsonElement root, string name)
    {
        var text = Text(root, name, false);
        if (text is null)
        {
            return null;
        }

        return DateTimeOffset.TryParseExact(text, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)
            ? time
            : throw new UpdateException(UpdateError.FeedInvalid, $"'{name}' in the feed must be a UTC time such as 2027-01-31T12:00:00Z, not '{text}'.");
    }

    private static bool Flag(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return false;
        }

        return value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : throw new UpdateException(UpdateError.FeedInvalid, $"'{name}' in the feed must be true or false.");
    }
}
