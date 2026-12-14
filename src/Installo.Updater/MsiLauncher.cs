using System.Diagnostics;
using Installo.Updates;

namespace Installo.Updater;

/// <summary>Starts the Windows Installer. A test double replaces it in tests.</summary>
internal interface IMsiLauncher
{
    /// <summary>Runs <c>msiexec /i</c> for the package.</summary>
    /// <param name="msiPath">The verified package.</param>
    /// <param name="silent">True for <c>/qn</c>, false for <c>/qb</c>.</param>
    /// <param name="maxWait">How long to wait for msiexec to finish.</param>
    /// <returns>The msiexec exit code, or <see cref="MsiLaunchResult.StillRunning"/> when it did not finish within <paramref name="maxWait"/>.</returns>
    int Run(string msiPath, bool silent, TimeSpan maxWait);
}

/// <summary>Special results of <see cref="IMsiLauncher.Run"/>.</summary>
internal static class MsiLaunchResult
{
    /// <summary>msiexec was started and is still running.</summary>
    public const int StillRunning = -1;
}

/// <summary>The real launcher: <c>msiexec.exe /i "package" /qb</c> (or <c>/qn</c>). The package is a major upgrade: its Upgrade table removes the old version.</summary>
internal sealed class MsiExecLauncher : IMsiLauncher
{
    /// <inheritdoc />
    public int Run(string msiPath, bool silent, TimeSpan maxWait)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        info.ArgumentList.Add("/i");
        info.ArgumentList.Add(msiPath);
        info.ArgumentList.Add(silent ? "/qn" : "/qb");
        try
        {
            using var process = Process.Start(info) ?? throw new UpdateException(UpdateError.LaunchFailed, "msiexec could not be started.");
            return process.WaitForExit(maxWait) ? process.ExitCode : MsiLaunchResult.StillRunning;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new UpdateException(UpdateError.LaunchFailed, "msiexec could not be started: " + ex.Message, ex);
        }
    }
}
