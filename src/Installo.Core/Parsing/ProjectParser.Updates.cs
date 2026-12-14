using System.Text.RegularExpressions;
using Installo.Core.Build;
using Installo.Core.Model;
using Installo.Updates;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for the optional 'updates' section. Mistakes become line-numbered diagnostics; nothing throws.
public static partial class ProjectParser
{
    private static readonly Regex UpdateChannelPattern = new("^[a-z0-9][a-z0-9._-]{0,31}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static UpdatesSpec? ReadUpdates(ParseContext ctx, YamlMappingNode? node)
    {
        if (node is null)
        {
            return null;
        }

        var map = new MapReader(ctx, node, "updates", "feed", "channel", "checkOnStart", "publicKey");
        var feed = map.String("feed", required: true);
        var key = map.String("publicKey", required: true);
        var channel = (map.String("channel") ?? "stable").Trim();
        var ok = feed is not null && key is not null;
        if (feed is not null && !SecureUrl.IsValid(feed))
        {
            ctx.Error(UpdateCodes.InvalidFeed, $"'feed' must be an https URL (for example https://example.com/acme/feed.json), not '{feed}'. Plain http is never used for updates, and the URL cannot contain a user name or password.", map.Get("feed")!);
            ok = false;
        }

        if (!UpdateChannelPattern.IsMatch(channel))
        {
            ctx.Error(UpdateCodes.InvalidChannel, $"Invalid channel '{channel}'. Use lower case letters, digits, '.', '_' and '-', at most 32 characters (for example stable or beta).", map.Get("channel")!);
            ok = false;
        }

        if (key is not null && key.Any(char.IsControl))
        {
            ctx.Error(UpdateCodes.InvalidPublicKeyPath, "'publicKey' must be the path of a PEM public key file, relative to the YAML file.", map.Get("publicKey")!);
            ok = false;
        }

        var checkOnStart = map.Bool("checkOnStart", true);
        return ok ? new UpdatesSpec(feed!, key!) { Channel = channel, CheckOnStart = checkOnStart } : null;
    }
}
