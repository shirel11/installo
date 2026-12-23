using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Installo.Updates;

/// <summary>
/// Remembers, per product, channel and public key, the highest feed <c>sequence</c> this user has seen, so that an old feed (which still has a
/// valid signature) is refused when somebody serves it again. One small text file per product in a folder of the user.
/// </summary>
/// <remarks>
/// It protects against the server and the network, not against the user, who owns the files. A missing or damaged file means "nothing seen yet",
/// and a folder that cannot be written only loses the memory: neither may stop updates.
/// </remarks>
public sealed class FeedHistory
{
    private readonly string _folder;

    /// <summary>Creates a history.</summary>
    /// <param name="folder">Folder of the files; created when needed.</param>
    public FeedHistory(string folder) => _folder = folder ?? throw new ArgumentNullException(nameof(folder));

    /// <summary>The history in the local application data folder of the current user, or null when the account has no such folder.</summary>
    public static FeedHistory? ForCurrentUser()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return root.Length == 0 ? null : new FeedHistory(Path.Combine(root, "Installo", "UpdateFeeds"));
    }

    /// <summary>Checks a verified feed against the history and records its sequence number.</summary>
    /// <param name="config">Settings of the product (product, channel and public key select the file).</param>
    /// <param name="feed">A feed whose signature was verified.</param>
    /// <exception cref="UpdateException">The feed is older than one seen before.</exception>
    public void Accept(UpdaterConfig config, UpdateFeed feed)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(feed);
        var path = FileFor(config);
        var seen = Read(path);
        if (seen is { } highest && (feed.Sequence ?? 0) < highest)
        {
            throw new UpdateException(UpdateError.FeedReplayed,
                (feed.Sequence is { } offered ? $"The update feed has the sequence number {offered}" : "The update feed has no sequence number")
                + $", but this computer has already seen {highest}. An old feed was served again. Nothing was installed.");
        }

        if (feed.Sequence is { } sequence && sequence != seen)
        {
            Write(path, sequence);
        }
    }

    private string FileFor(UpdaterConfig config)
    {
        var identity = string.Join('\n', config.Product.ToUpperInvariant(), config.Channel.ToUpperInvariant(), config.PublicKey.ReplaceLineEndings("\n").Trim());
        return Path.Combine(_folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..32].ToLowerInvariant() + ".txt");
    }

    private static long? Read(string path)
    {
        try
        {
            return long.TryParse(File.ReadAllText(path).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0 ? value : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Write(string path, long sequence)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temporary, sequence.ToString(CultureInfo.InvariantCulture));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // See the remarks: without the memory the update still works, only a replay before the expiry is not noticed.
        }
    }
}
