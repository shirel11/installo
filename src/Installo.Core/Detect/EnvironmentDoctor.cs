using System.Diagnostics;
using System.Runtime.InteropServices;
using Installo.Core.Build;
using Installo.Core.Build.EmbeddedUi;
using Installo.Core.Bundle;
using Installo.Core.Outputs.Msix;
using Installo.Core.Patching;
using Installo.Core.Signing;
using Installo.Core.Validation;

namespace Installo.Core.Detect;

/// <summary>Result of one environment check.</summary>
/// <param name="Id">Stable id, for example <c>signtool</c>.</param>
/// <param name="Title">What was checked.</param>
/// <param name="Status"><c>ok</c> (found), <c>warning</c> (missing, some features will not work) or <c>info</c> (a fact, nothing to fix).</param>
/// <param name="Detail">What was found: a version or a path, or what is missing.</param>
/// <param name="Needed">What needs it, for example <c>installo sign</c>; empty for facts.</param>
/// <param name="Fix">How to fix a warning; empty otherwise.</param>
public sealed record EnvironmentCheck(string Id, string Title, string Status, string Detail, string Needed, string Fix);

/// <summary>All checks of <see cref="EnvironmentDoctor.Run"/>.</summary>
/// <param name="Healthy">True when no check is a warning.</param>
/// <param name="Checks">The checks in a fixed order.</param>
public sealed record EnvironmentReport(bool Healthy, IReadOnlyList<EnvironmentCheck> Checks);

/// <summary>
/// Checks that this machine has what Installo's commands need: Windows Installer, the .NET runtime, the Windows SDK tools (signtool, ICE rules,
/// PatchWiz, makeappx), the native UI and bootstrapper builds, the updater and Windows Sandbox. Read only: nothing is installed or extracted.
/// </summary>
public static class EnvironmentDoctor
{
    /// <summary>Runs every check.</summary>
    public static EnvironmentReport Run()
    {
        var checks = new List<EnvironmentCheck>
        {
            Info("os", "Windows", RuntimeInformation.OSDescription),
            Info("runtime", ".NET runtime", RuntimeInformation.FrameworkDescription + ", " + RuntimeInformation.ProcessArchitecture),
            WindowsInstaller(),
            Tool("signtool", "signtool.exe (Windows SDK)", SignToolLocator.Find(), "installo sign, installo build with a signing section",
                $"Install the Windows SDK, or set {SignToolLocator.EnvironmentVariable} to the full path of signtool.exe."),
            IceRules(),
            Tool("patchwiz", "PatchWiz.dll (Windows SDK)", PatchWizLocator.TryLocate(), "installo patch",
                "Install the Windows SDK and select the component \"MSI Tools\"."),
            Tool("makeappx", "makeappx.exe (Windows SDK)", MakeAppxLocator.Find(), "MSIX output (outputs.msix)",
                $"Install the Windows SDK, or set {MakeAppxLocator.EnvironmentVariable} to the full path of makeappx.exe."),
            Tool("embeddedUi", "Installer UI (InstalloEmbeddedUi.dll)", EmbeddedUiLocator.FindDll("x64")?.FullName, "the modern installer dialogs; without it the classic dialogs are used",
                $"Run src\\Native\\EmbeddedUi\\build-native.ps1, or set {EmbeddedUiLocator.DllDirectoryVariable}."),
            Tool("bootstrapper", "Setup bootstrapper (InstalloSetup.exe)", BootstrapperLocator.Find("x64")?.FullName, "setup.exe for projects with prerequisites",
                $"Run src\\Native\\Bootstrapper\\build-native.ps1, or set {BootstrapperLocator.DirectoryVariable}."),
            Tool("updater", "Updater (Installo.Updater.exe)", UpdaterLocator.Find()?.FullName, "products with an updates section",
                $"Build the Installo.Updater project, or set {UpdaterLocator.DirectoryVariable}."),
            Sandbox(),
        };
        return new EnvironmentReport(checks.All(c => c.Status != "warning"), checks);
    }

    private static EnvironmentCheck Info(string id, string title, string detail) => new(id, title, "info", detail, "", "");

    private static EnvironmentCheck Tool(string id, string title, string? path, string needed, string fix) =>
        path is null
            ? new EnvironmentCheck(id, title, "warning", "Not found.", needed, fix)
            : new EnvironmentCheck(id, title, "ok", path, needed, "");

    private static EnvironmentCheck WindowsInstaller()
    {
        var msi = Path.Combine(Environment.SystemDirectory, "msi.dll");
        try
        {
            return File.Exists(msi)
                ? new EnvironmentCheck("msi", "Windows Installer (msi.dll)", "ok", "Version " + FileVersionInfo.GetVersionInfo(msi).FileVersion, "every command that writes or reads an MSI", "")
                : new EnvironmentCheck("msi", "Windows Installer (msi.dll)", "warning", "msi.dll was not found in the system folder.", "every command that writes or reads an MSI", "Run Installo on Windows.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new EnvironmentCheck("msi", "Windows Installer (msi.dll)", "warning", ex.Message, "every command that writes or reads an MSI", "Check the permissions of the system folder.");
        }
    }

    // darice.cub is found, taken from the SDK's MsiVal2 package or cached on first use; this only looks, it never extracts.
    private static EnvironmentCheck IceRules()
    {
        const string needed = "ICE validation (installo build, installo validate)";
        var fix = $"Install the Windows SDK component \"MSI Tools\", or set {IceCubLocator.EnvironmentVariable} to the full path of darice.cub.";
        var env = Environment.GetEnvironmentVariable(IceCubLocator.EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(env))
        {
            return File.Exists(env)
                ? new EnvironmentCheck("ice", "ICE rules (darice.cub)", "ok", env, needed, "")
                : new EnvironmentCheck("ice", "ICE rules (darice.cub)", "warning", $"{IceCubLocator.EnvironmentVariable} points to a file that does not exist: {env}", needed, fix);
        }

        var cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Installo", "cache", "darice.cub");
        if (File.Exists(cache))
        {
            return new EnvironmentCheck("ice", "ICE rules (darice.cub)", "ok", cache, needed, "");
        }

        try
        {
            if (IceCubLocator.KitsBin() is { } bin)
            {
                foreach (var version in IceCubLocator.VersionDirs(bin))
                {
                    foreach (var candidate in new[] { Path.Combine(version, "x86", "darice.cub"), Path.Combine(version, "Msi", "darice.cub"), Path.Combine(version, "x86", "MsiVal2-x86_en-us.msi") })
                    {
                        if (File.Exists(candidate))
                        {
                            return new EnvironmentCheck("ice", "ICE rules (darice.cub)", "ok", candidate, needed, "");
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Treated as not found below.
        }

        return new EnvironmentCheck("ice", "ICE rules (darice.cub)", "warning", "Not found.", needed, fix);
    }

    private static EnvironmentCheck Sandbox()
    {
        var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "WindowsSandbox.exe");
        return File.Exists(exe)
            ? new EnvironmentCheck("sandbox", "Windows Sandbox", "ok", exe, "installo test, installo repackage", "")
            : new EnvironmentCheck("sandbox", "Windows Sandbox", "warning", "Not installed.", "installo test, installo repackage",
                "Turn on the Windows feature \"Windows Sandbox\" (Windows Pro or Enterprise, with virtualization enabled), then restart.");
    }
}
