using Installo.Core.Outputs;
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

        var url = ctx.Args.Get("url");
        if (!SecureUrl.IsValid(url))
        {
            ctx.Err.WriteLine("error: --url must be the https address where the MSI will be published (plain http is refused).");
            return 1;
        }

        var envName = ctx.Args.Get("key-env");
        var keyFile = ctx.Args.Get("key-file");
        if ((envName is null) == (keyFile is null))
        {
            ctx.Err.WriteLine("error: give the private key with exactly one of --key-env <environment variable name> and --key-file <PEM file>. The key is never stored.");
            return 1;
        }

        string? keyPem;
        if (envName is not null)
        {
            keyPem = Environment.GetEnvironmentVariable(envName);
            if (string.IsNullOrWhiteSpace(keyPem))
            {
                ctx.Err.WriteLine($"error: the environment variable '{envName}' is not set or is empty.");
                return 1;
            }

            if (!keyPem.Contains('\n') && keyPem.Contains("\\n", StringComparison.Ordinal))
                keyPem = keyPem.Replace("\\n", "\n", StringComparison.Ordinal);
        }
        else
        {
            try
            {
                keyPem = File.ReadAllText(Path.GetFullPath(keyFile!));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ctx.Err.WriteLine($"error: the key file could not be read: {ex.Message}");
                return 1;
            }
        }

        string notes = ctx.Args.Get("notes") ?? "";
        if (ctx.Args.Get("notes-file") is { } notesFile)
        {
            try
            {
                notes = File.ReadAllText(Path.GetFullPath(notesFile));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ctx.Err.WriteLine($"error: the release notes file could not be read: {ex.Message}");
                return 1;
            }
        }

        try
        {
            var info = MsiInfo.Read(msi);
            var feed = new UpdateFeed
            {
                Product = ctx.Args.Get("product") ?? info.ProductName,
                Channel = ctx.Args.Get("channel") ?? "stable",
                Version = ctx.Args.Get("version") ?? info.ProductVersion,
                MsiUrl = url!,
                Sha256 = info.Sha256.ToLowerInvariant(),
                Size = info.FileSize,
                ReleaseNotes = notes.Length == 0 ? null : notes.Replace("\r\n", "\n", StringComparison.Ordinal),
                MinimumVersion = ctx.Args.Get("minimum-version"),
                Rollback = ctx.Args.Has("rollback"),
            };

            var json = feed.ToJsonBytes();
            UpdateFeed.Parse(json); // the written feed must pass the same checks as the updater applies
            var signature = FeedSignature.Sign(json, keyPem);

            var output = Path.GetFullPath(ctx.Args.Get("output") ?? Path.Combine(Path.GetDirectoryName(msi)!, "feed.json"));
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            File.WriteAllBytes(output, json);
            File.WriteAllText(output + ".sig", signature + "\n");
            ctx.Out.WriteLine($"Wrote {ctx.Printer.RelativePath(output)} and {ctx.Printer.RelativePath(output + ".sig")}");
            ctx.Out.WriteLine($"  {feed.Product} {feed.Version} on channel {feed.Channel}, sha256 {feed.Sha256}, {feed.Size} bytes");
            ctx.Out.WriteLine("Publish both files next to each other, byte for byte, and the MSI at the --url address.");
            return 0;
        }
        catch (UpdateException ex)
        {
            ctx.Err.WriteLine($"error: {ex.Message}");
            return 1;
        }
    }
}
