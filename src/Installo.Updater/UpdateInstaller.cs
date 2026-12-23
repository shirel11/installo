using System.Security.Cryptography;
using Installo.Updates;

namespace Installo.Updater;

/// <summary>What <see cref="UpdateInstaller.InstallAsync"/> did.</summary>
/// <param name="ExitCode">msiexec exit code, or <see cref="MsiLaunchResult.StillRunning"/>.</param>
/// <param name="Version">Version that was installed.</param>
internal sealed record InstallOutcome(int ExitCode, string Version);

/// <summary>
/// Downloads the MSI of a verified feed and installs it, but only after every check passed: https, size, SHA-256, and (when the product has a
/// signing section) the Authenticode signature and its publisher. The checks run on a file that is held open from before the checks until the
/// installer ended, so that nobody can replace or change it (others may read it, none may write, rename or delete it).
/// </summary>
internal sealed class UpdateInstaller
{
    private const long MaxMsiBytes = 4L * 1024 * 1024 * 1024;

    private readonly HttpClient _http;
    private readonly IAuthenticodeVerifier _verifier;
    private readonly IMsiLauncher _launcher;
    private readonly string _tempRoot;
    private readonly Func<Guid, IEnumerable<string>> _installedPackages;

    public UpdateInstaller(HttpClient http, IAuthenticodeVerifier verifier, IMsiLauncher launcher, string? tempRoot = null, Func<Guid, IEnumerable<string>>? installedPackages = null)
    {
        _installedPackages = installedPackages ?? InstalledPackages.Find;
        _http = http;
        _verifier = verifier;
        _launcher = launcher;
        _tempRoot = tempRoot ?? Path.GetTempPath();
    }

    /// <summary>Installs the release of a check result.</summary>
    /// <param name="config">Updater settings.</param>
    /// <param name="check">Result of the signature-verified check; must be <see cref="UpdateStatus.Available"/>.</param>
    /// <param name="silent">No installer window.</param>
    /// <param name="wait">Wait until the installer finished (otherwise only a short time, see <see cref="HoldTime"/>).</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <exception cref="UpdateException">A check failed. Nothing was started.</exception>
    public async Task<InstallOutcome> InstallAsync(UpdaterConfig config, UpdateCheckResult check, bool silent, bool wait, CancellationToken cancellationToken = default)
    {
        if (check.Status == UpdateStatus.DowngradeRefused)
        {
            throw new UpdateException(UpdateError.Downgrade,
                $"The feed offers version {check.Feed.Version}, which is older than the installed {check.CurrentVersion}, and the feed does not allow a rollback. Nothing was installed.");
        }

        if (check.Status != UpdateStatus.Available)
        {
            throw new UpdateException(UpdateError.Downgrade, "There is nothing to install: the installed version is current.");
        }

        var feed = check.Feed;
        var uri = SecureUrl.Require(feed.MsiUrl, "msiUrl");
        RemoveOldDownloads(_tempRoot);
        var folder = Path.Combine(_tempRoot, "Installo-Update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "update.msi");
        var keep = false;
        try
        {
            var downloadedHash = await DownloadAsync(uri, path, feed.Size, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(downloadedHash, feed.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw HashMismatch(feed.Sha256, downloadedHash);
            }

            // Lock the file first, then verify the locked file: all checks below see exactly the bytes the installer will read.
            using var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (feed.Size is { } expected && locked.Length != expected)
            {
                throw new UpdateException(UpdateError.SizeMismatch, $"The downloaded package has {locked.Length} bytes but the feed says {expected}. Nothing was installed.");
            }

            var lockedHash = Convert.ToHexString(await SHA256.HashDataAsync(locked, cancellationToken).ConfigureAwait(false)).ToLowerInvariant();
            if (!string.Equals(lockedHash, feed.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw HashMismatch(feed.Sha256, lockedHash);
            }

            if (config.RequireSignedMsi && !_verifier.IsSigned(path, out var detail))
            {
                throw new UpdateException(UpdateError.NotSigned,
                    $"The downloaded package has no valid Authenticode signature, and this product requires one. {detail} Nothing was installed.");
            }

            if (config.RequireSignedMsi)
            {
                RequireInstalledPublisher(config.UpgradeCode, path);
            }

            var exit = _launcher.Run(path, locked.SafeFileHandle, silent, wait ? Timeout.InfiniteTimeSpan : HoldTime);
            keep = exit == MsiLaunchResult.StillRunning;
            return new InstallOutcome(exit, feed.Version);
        }
        finally
        {
            if (!keep)
            {
                TryDelete(folder);
            }
        }
    }

    /// <summary>
    /// A valid signature only says that somebody signed the package. It must be the publisher of the installed product, so that a stolen feed key alone is
    /// not enough. When that publisher cannot be read nothing is installed: a check that is skipped quietly protects nobody.
    /// </summary>
    /// <remarks>
    /// The installed packages are in a folder only administrators can write, so who signed them is read without validating the signature again: an
    /// expired certificate or a root this computer no longer trusts must not stop updates. Every installed product with the upgrade code counts,
    /// because a standard user can install one of their own.
    /// </remarks>
    private void RequireInstalledPublisher(Guid upgradeCode, string path)
    {
        var installed = _installedPackages(upgradeCode).Select(_verifier.Publisher).ToList();
        if (installed.Count == 0 || installed.Contains(null))
        {
            throw new UpdateException(UpdateError.PublisherUnknown,
                (installed.Count == 0 ? "The installed package was not found" : "The installed package has no signature with a readable publisher")
                + ", so the publisher of the new package cannot be compared with it. Nothing was installed. Install this release by hand.");
        }

        var offered = _verifier.Publisher(path);
        if (installed.Find(p => !string.Equals(p, offered, StringComparison.OrdinalIgnoreCase)) is { } other)
        {
            throw new UpdateException(UpdateError.PublisherMismatch,
                $"The downloaded package is signed by '{offered ?? "unknown"}', but the installed product is signed by '{other}'. Nothing was installed.");
        }
    }

    /// <summary>How long the updater waits for a result after msiexec started when the caller does not wait for the end of the installation.</summary>
    public static TimeSpan HoldTime { get; set; } = TimeSpan.FromSeconds(15);

    private static UpdateException HashMismatch(string expected, string actual) =>
        new(UpdateError.HashMismatch, $"The SHA-256 of the downloaded package ({actual}) is not the one in the feed ({expected}). The file was damaged or replaced. Nothing was installed.");

    private async Task<string> DownloadAsync(Uri uri, string path, long? expectedSize, CancellationToken cancellationToken)
    {
        var limit = expectedSize ?? MaxMsiBytes;
        try
        {
            using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if ((response.RequestMessage?.RequestUri ?? uri).Scheme != Uri.UriSchemeHttps)
            {
                throw new UpdateException(UpdateError.InsecureUrl, $"'{uri}' redirected to a URL that is not https. Nothing was installed.");
            }

            response.EnsureSuccessStatusCode();
            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var hash = SHA256.Create();
            await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > limit)
                {
                    throw new UpdateException(expectedSize is null ? UpdateError.DownloadFailed : UpdateError.SizeMismatch,
                        $"The download is larger than the allowed {limit} bytes. Nothing was installed.");
                }

                hash.TransformBlock(buffer, 0, read, null, 0);
                await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            hash.TransformFinalBlock([], 0, 0);
            return Convert.ToHexString(hash.Hash!).ToLowerInvariant();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            throw new UpdateException(UpdateError.DownloadFailed, $"'{uri}' could not be downloaded: {ex.Message}", ex);
        }
    }

    private static void TryDelete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The folder stays in %TEMP%; it holds only the already checked package.
        }
    }

    /// <summary>
    /// Deletes download folders of earlier updates. Without --wait the updater returns while msiexec still reads
    /// the package, so it cannot delete its own download; Windows Installer keeps its own cached copy.
    /// </summary>
    internal static void RemoveOldDownloads(string tempRoot)
    {
        foreach (var dir in Directory.EnumerateDirectories(tempRoot, "Installo-Update-*"))
        {
            if (Directory.GetLastWriteTimeUtc(dir) > DateTime.UtcNow.AddHours(-1))
            {
                continue; // ponytail: an hour is enough for any msiexec still reading it
            }

            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
