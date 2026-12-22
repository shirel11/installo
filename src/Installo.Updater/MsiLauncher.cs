using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Installo.Updates;
using Microsoft.Win32.SafeHandles;

namespace Installo.Updater;

/// <summary>Starts the Windows Installer. A test double replaces it in tests.</summary>
internal interface IMsiLauncher
{
    /// <summary>Runs <c>msiexec /i</c> for the package.</summary>
    /// <param name="msiPath">The verified package.</param>
    /// <param name="package">Open handle of the package that denies writing and deleting; msiexec gets a copy, so the package stays locked until msiexec ends.</param>
    /// <param name="silent">True for <c>/qn</c>, false for <c>/qb</c>.</param>
    /// <param name="maxWait">How long to wait for msiexec to finish.</param>
    /// <returns>The msiexec exit code, or <see cref="MsiLaunchResult.StillRunning"/> when it did not finish within <paramref name="maxWait"/>.</returns>
    int Run(string msiPath, SafeFileHandle package, bool silent, TimeSpan maxWait);
}

/// <summary>Special results of <see cref="IMsiLauncher.Run"/>.</summary>
internal static class MsiLaunchResult
{
    /// <summary>msiexec was started and is still running.</summary>
    public const int StillRunning = -1;
}

/// <summary>The real launcher: <c>msiexec.exe /i "package" /qb</c> (or <c>/qn</c>). The package is a major upgrade: its Upgrade table removes the old version.</summary>
internal sealed partial class MsiExecLauncher : IMsiLauncher
{
    private const uint DuplicateSameAccess = 2;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DuplicateHandle(IntPtr sourceProcess, SafeFileHandle source, IntPtr targetProcess, out IntPtr target, uint access,
        [MarshalAs(UnmanagedType.Bool)] bool inherit, uint options);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GetCurrentProcess();

    /// <summary>
    /// Puts a copy of an open file handle into another process. It is never used there; it only keeps the sharing mode of the file (no writing, no
    /// deleting) in force until that process ends, also when this process ends first.
    /// </summary>
    /// <returns>False when Windows refused the copy.</returns>
    internal static bool HoldUntilExit(Process process, SafeFileHandle file) =>
        DuplicateHandle(GetCurrentProcess(), file, process.Handle, out _, 0, false, DuplicateSameAccess);

    /// <inheritdoc />
    public int Run(string msiPath, SafeFileHandle package, bool silent, TimeSpan maxWait)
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
            // The Windows Installer service reads the package after the user answered the UAC prompt, which can be long after this process ended.
            // Without the copy this process keeps its own handle, and so has to stay until msiexec ends.
            if (!process.HasExited && !HoldUntilExit(process, package))
            {
                maxWait = Timeout.InfiniteTimeSpan;
            }

            return process.WaitForExit(maxWait) ? process.ExitCode : MsiLaunchResult.StillRunning;
        }
        catch (Win32Exception ex)
        {
            throw new UpdateException(UpdateError.LaunchFailed, "msiexec could not be started: " + ex.Message, ex);
        }
    }
}
