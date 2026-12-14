using System.Diagnostics;
using System.Text.Json;

namespace Installo.Updates;

/// <summary>Result of <see cref="UpdaterClient.CheckAsync"/>.</summary>
/// <param name="UpdateAvailable">True when a newer version can be installed.</param>
/// <param name="CurrentVersion">Installed version.</param>
/// <param name="Version">Offered version, or null when none.</param>
/// <param name="Channel">Channel.</param>
/// <param name="ReleaseNotes">Release notes of the offered version, or null.</param>
/// <param name="Error">Error text when the check failed, otherwise null.</param>
public sealed record UpdaterCheckInfo(bool UpdateAvailable, string? CurrentVersion, string? Version, string? Channel, string? ReleaseNotes, string? Error);

/// <summary>
/// For applications: asks the installed <c>Installo.Updater.exe</c> whether an update exists and starts the update.
/// The updater does all verification itself; this class only runs it and reads its JSON answer.
/// </summary>
public sealed class UpdaterClient
{
    /// <summary>Exit code of <c>--check</c> when a newer version exists.</summary>
    public const int ExitUpdateAvailable = 10;

    private readonly string _updaterPath;

    /// <summary>Creates a client.</summary>
    /// <param name="updaterPath">Path of <c>Installo.Updater.exe</c>. Default: <c>Updater\Installo.Updater.exe</c> next to the application, which is where the installer puts it.</param>
    public UpdaterClient(string? updaterPath = null) =>
        _updaterPath = updaterPath ?? Path.Combine(AppContext.BaseDirectory, "Updater", "Installo.Updater.exe");

    /// <summary>True when the updater file exists.</summary>
    public bool IsInstalled => File.Exists(_updaterPath);

    /// <summary>Runs <c>Installo.Updater.exe --check</c> and reads its answer.</summary>
    /// <param name="cancellationToken">Cancellation; the updater is stopped.</param>
    /// <exception cref="UpdateException">The updater is missing or could not be started.</exception>
    public async Task<UpdaterCheckInfo> CheckAsync(CancellationToken cancellationToken = default)
    {
        var info = NewStartInfo("--check");
        info.RedirectStandardOutput = true;
        using var process = Start(info);
        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var document = JsonDocument.Parse(output);
            var root = document.RootElement;
            string? Text(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            return new UpdaterCheckInfo(
                root.TryGetProperty("updateAvailable", out var a) && a.ValueKind == JsonValueKind.True,
                Text("currentVersion"), Text("version"), Text("channel"), Text("releaseNotes"), Text("error"));
        }
        catch (JsonException)
        {
            return new UpdaterCheckInfo(false, null, null, null, null, "The updater did not return a valid answer (exit code " + process.ExitCode + ").");
        }
    }

    /// <summary>
    /// Starts <c>Installo.Updater.exe --update</c> and returns at once. The updater downloads, verifies and installs; the application should exit
    /// so that its files can be replaced.
    /// </summary>
    /// <param name="silent">True for no installer window (<c>/qn</c>); false shows the basic installer progress (<c>/qb</c>).</param>
    /// <exception cref="UpdateException">The updater is missing or could not be started.</exception>
    public void StartUpdate(bool silent = false)
    {
        var info = NewStartInfo(silent ? "--update --silent" : "--update");
        info.CreateNoWindow = false;
        using var process = Start(info);
    }

    private ProcessStartInfo NewStartInfo(string arguments) => new(_updaterPath, arguments)
    {
        UseShellExecute = false,
        CreateNoWindow = true,
        WorkingDirectory = Path.GetDirectoryName(_updaterPath) ?? "",
    };

    private Process Start(ProcessStartInfo info)
    {
        if (!File.Exists(_updaterPath))
        {
            throw new UpdateException(UpdateError.LaunchFailed, $"The updater '{_updaterPath}' was not found. The product was installed without updates.");
        }

        try
        {
            return Process.Start(info) ?? throw new UpdateException(UpdateError.LaunchFailed, "The updater could not be started.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new UpdateException(UpdateError.LaunchFailed, "The updater could not be started: " + ex.Message, ex);
        }
    }
}
