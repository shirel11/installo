using System.Text.Encodings.Web;
using System.Text.Json;
using Installo.Updates;

namespace Installo.Updater;

/// <summary>Command line of <c>Installo.Updater.exe</c>: <c>--check</c>, <c>--update</c>, <c>--silent</c>, <c>--wait</c>, <c>--config &lt;path&gt;</c>.</summary>
internal static class UpdaterApp
{
    /// <summary>Exit code of <c>--check</c> when a newer version exists.</summary>
    public const int ExitUpdateAvailable = UpdaterClient.ExitUpdateAvailable;

    /// <summary>Exit code for failed checks or a failed download.</summary>
    public const int ExitError = 1;

    /// <summary>Exit code for a wrong command line.</summary>
    public const int ExitUsage = 2;

    /// <summary>Exit code when msiexec ran and reported a failure.</summary>
    public const int ExitInstallerFailed = 3;

    private const string Usage = "Usage: Installo.Updater --check | --update [--silent] [--wait] [--config <installo-updater.json>]";

    public static async Task<int> RunAsync(string[] args, TextWriter stdout, TextWriter stderr, HttpClient http, IAuthenticodeVerifier verifier, IMsiLauncher launcher, string? tempRoot = null, FeedHistory? history = null, CancellationToken cancellationToken = default)
    {
        bool check = false, update = false, silent = false, wait = false;
        string? configPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--check": check = true; break;
                case "--update": update = true; break;
                case "--silent": silent = true; break;
                case "--wait": wait = true; break;
                case "--config" when i + 1 < args.Length: configPath = args[++i]; break;
                default:
                    stderr.WriteLine($"error: unknown or incomplete option '{args[i]}'. {Usage}");
                    return ExitUsage;
            }
        }

        if (check == update)
        {
            stderr.WriteLine("error: give exactly one of --check and --update. " + Usage);
            return ExitUsage;
        }

        UpdaterConfig? config = null;
        UpdateCheckResult? result = null;
        try
        {
            config = UpdaterConfig.Load(configPath ?? Path.Combine(AppContext.BaseDirectory, UpdaterConfig.FileName));
            result = await new UpdateChecker(http, history).CheckAsync(config, cancellationToken).ConfigureAwait(false);
            if (check)
            {
                WriteCheck(stdout, config, result, null);
                return result.Status == UpdateStatus.Available ? ExitUpdateAvailable : 0;
            }

            if (result.Status == UpdateStatus.UpToDate)
            {
                stdout.WriteLine($"Version {config.CurrentVersion} is the newest version. Nothing to do.");
                return 0;
            }

            if (!config.RequireSignedMsi)
            {
                stdout.WriteLine("Note: this product was built without a 'signing' section, so the signature and the publisher of the package are not checked.");
            }

            var outcome = await new UpdateInstaller(http, verifier, launcher, tempRoot).InstallAsync(config, result, silent, wait, cancellationToken).ConfigureAwait(false);
            switch (outcome.ExitCode)
            {
                case MsiLaunchResult.StillRunning:
                    stdout.WriteLine($"The installer for version {outcome.Version} was started.");
                    return 0;
                case 0 or 1641 or 3010:
                    stdout.WriteLine($"Version {outcome.Version} was installed" + (outcome.ExitCode == 0 ? "." : " (a restart is needed)."));
                    return 0;
                default:
                    stderr.WriteLine($"error: the installer finished with exit code {outcome.ExitCode}. The previous version stays installed unless the installer says otherwise.");
                    return ExitInstallerFailed;
            }
        }
        catch (UpdateException ex)
        {
            if (check)
            {
                WriteCheck(stdout, config, result, ex);
            }
            else
            {
                stderr.WriteLine($"error: {ex.Message}");
            }

            return ExitError;
        }
    }

    private static void WriteCheck(TextWriter stdout, UpdaterConfig? config, UpdateCheckResult? result, UpdateException? error)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteBoolean("updateAvailable", error is null && result?.Status == UpdateStatus.Available);
            writer.WriteString("status", error is not null ? "error" : result!.Status switch
            {
                UpdateStatus.Available => "available",
                UpdateStatus.DowngradeRefused => "downgradeRefused",
                _ => "upToDate",
            });
            if (config is not null)
            {
                writer.WriteString("currentVersion", config.CurrentVersion);
                writer.WriteString("channel", config.Channel);
            }

            if (error is null && result is not null && result.Status != UpdateStatus.DowngradeRefused)
            {
                writer.WriteString("version", result.Feed.Version);
                writer.WriteString("releaseNotes", result.Feed.ReleaseNotes ?? "");
                writer.WriteBoolean("rollback", result.IsRollback);
            }

            if (error is not null)
            {
                writer.WriteString("errorCode", error.Error.ToString());
                writer.WriteString("error", error.Message);
            }

            writer.WriteEndObject();
        }

        stdout.WriteLine(System.Text.Encoding.UTF8.GetString(stream.ToArray()));
    }
}
