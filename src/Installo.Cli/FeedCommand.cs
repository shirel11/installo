using Installo.Core.Authoring;
using Installo.Updates;

namespace Installo.Cli;

internal static partial class Commands
{
    /// <summary>
    /// <c>installo feed &lt;msi&gt;</c>: writes the update feed (JSON) for a built MSI and signs it. The SHA-256 and the size come from the MSI;
    /// the product name and version default to the MSI properties. The private key is read from an environment variable or a file and is never stored or printed.
    /// </summary>
    public static int Feed(CommandContext ctx)
    {
        if (ctx.Args.Positionals.Count != 1)
        {
            ctx.Err.WriteLine("error: feed needs one argument: the path of the .msi file.");
            return 1;
        }

        var msi = Path.GetFullPath(ctx.Args.Positionals[0]);
        if (!File.Exists(msi))
        {
            ctx.Err.WriteLine($"error: file not found: {ctx.Printer.RelativePath(msi)}");
            return 1;
        }

        try
        {
            var result = FeedPublisher.Publish(new FeedRequest(msi, ctx.Args.Get("url"))
            {
                KeyEnv = ctx.Args.Get("key-env"),
                KeyFile = ctx.Args.Get("key-file"),
                Notes = ctx.Args.Get("notes"),
                NotesFile = ctx.Args.Get("notes-file"),
                Product = ctx.Args.Get("product"),
                Channel = ctx.Args.Get("channel"),
                Version = ctx.Args.Get("version"),
                MinimumVersion = ctx.Args.Get("minimum-version"),
                Rollback = ctx.Args.Has("rollback"),
                Output = ctx.Args.Get("output"),
            });
            var feed = result.Feed;
            ctx.Out.WriteLine($"Wrote {ctx.Printer.RelativePath(result.FeedPath)} and {ctx.Printer.RelativePath(result.SignaturePath)}");
            ctx.Out.WriteLine($"  {feed.Product} {feed.Version} on channel {feed.Channel}, sha256 {feed.Sha256}, {feed.Size} bytes");
            ctx.Out.WriteLine("Publish both files next to each other, byte for byte, and the MSI at the --url address.");
            return 0;
        }
        catch (Exception ex) when (ex is UpdateException or FeedRequestException)
        {
            ctx.Err.WriteLine($"error: {ex.Message}");
            return 1;
        }
    }
}
