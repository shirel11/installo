using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Installo.Updates;

/// <summary>Settings of the installed updater. The build writes them to <c>installo-updater.json</c> next to <c>Installo.Updater.exe</c>.</summary>
public sealed record UpdaterConfig
{
    /// <summary>File name of the configuration next to the updater.</summary>
    public const string FileName = "installo-updater.json";

    /// <summary>Product name; the feed must name the same product.</summary>
    public required string Product { get; init; }

    /// <summary>Channel to follow, for example <c>stable</c>.</summary>
    public required string Channel { get; init; }

    /// <summary>https address of the feed. The signature is read from the same address plus <c>.sig</c>.</summary>
    public required string FeedUrl { get; init; }

    /// <summary>Version of the installed product.</summary>
    public required string CurrentVersion { get; init; }

    /// <summary>UpgradeCode of the product (informational; the MSI itself performs the major upgrade).</summary>
    public Guid UpgradeCode { get; init; }

    /// <summary>PEM text of the public key that verifies the feed signature.</summary>
    public required string PublicKey { get; init; }

    /// <summary>True when the downloaded MSI must carry a valid Authenticode signature (the product has a <c>signing</c> section).</summary>
    public bool RequireSignedMsi { get; init; }

    /// <summary>
    /// True when a feed must have <c>sequence</c> and <c>expires</c>, so that a feed from before they existed cannot be served again, whatever this
    /// user has seen. True in every configuration written now; false when the file does not have the field (a product built earlier).
    /// </summary>
    public bool RequireNumberedFeed { get; init; } = true;

    /// <summary>True when the application should ask for updates at start (it calls the updater; nothing starts by itself).</summary>
    public bool CheckOnStart { get; init; } = true;

    /// <summary>Reads and validates a configuration file.</summary>
    /// <param name="path">Path of <c>installo-updater.json</c>.</param>
    /// <exception cref="UpdateException">The file is missing or not valid.</exception>
    public static UpdaterConfig Load(string path)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new UpdateException(UpdateError.ConfigInvalid, $"The updater configuration '{path}' could not be read: {ex.Message}", ex);
        }

        return Parse(bytes);
    }

    /// <summary>Parses and validates configuration bytes.</summary>
    /// <param name="json">UTF-8 JSON.</param>
    /// <exception cref="UpdateException">The configuration is not valid.</exception>
    public static UpdaterConfig Parse(byte[] json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            string Need(string name) =>
                root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())
                    ? v.GetString()!
                    : throw new UpdateException(UpdateError.ConfigInvalid, $"The updater configuration has no '{name}'.");

            var config = new UpdaterConfig
            {
                Product = Need("product"),
                Channel = Need("channel"),
                FeedUrl = Need("feedUrl"),
                CurrentVersion = Need("currentVersion"),
                PublicKey = Need("publicKey"),
                UpgradeCode = root.TryGetProperty("upgradeCode", out var code) && Guid.TryParse(code.GetString(), out var guid) ? guid : Guid.Empty,
                RequireSignedMsi = root.TryGetProperty("requireSignedMsi", out var req) && req.ValueKind == JsonValueKind.True,
                RequireNumberedFeed = root.TryGetProperty("requireNumberedFeed", out var numbered) && numbered.ValueKind != JsonValueKind.False,
                CheckOnStart = !root.TryGetProperty("checkOnStart", out var start) || start.ValueKind != JsonValueKind.False,
            };
            SecureUrl.Require(config.FeedUrl, "feedUrl");
            UpdateVersion.Parse(config.CurrentVersion, "currentVersion");
            FeedSignature.ValidatePublicKey(config.PublicKey);
            return config;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new UpdateException(UpdateError.ConfigInvalid, "The updater configuration is not valid JSON: " + ex.Message, ex);
        }
    }

    /// <summary>Writes the configuration as indented JSON in a fixed field order.</summary>
    public byte[] ToJsonBytes()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteString("product", Product);
            writer.WriteString("channel", Channel);
            writer.WriteString("feedUrl", FeedUrl);
            writer.WriteString("currentVersion", CurrentVersion);
            writer.WriteString("upgradeCode", UpgradeCode.ToString("B").ToUpperInvariant());
            writer.WriteString("publicKey", PublicKey.Replace("\r\n", "\n", StringComparison.Ordinal));
            writer.WriteBoolean("requireSignedMsi", RequireSignedMsi);
            writer.WriteBoolean("requireNumberedFeed", RequireNumberedFeed);
            writer.WriteBoolean("checkOnStart", CheckOnStart);
            writer.WriteEndObject();
        }

        return [.. stream.ToArray(), .. Encoding.UTF8.GetBytes("\n")];
    }
}
