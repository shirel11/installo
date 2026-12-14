using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Installo.Core.Diagnostics;
using Installo.Core.Msi;

namespace Installo.Core.Patching;

/// <summary>
/// Offline patch validation. It extracts the baseline and the target to temporary administrative images
/// (<c>ACTION=ADMIN</c>: files are only copied, nothing is installed or registered), applies the patch to the baseline image
/// and compares the result with the target image file by file.
/// </summary>
public static partial class PatchValidator
{
    private const uint InstallUiLevelNone = 2;
    private const int InstallTypeNetworkImage = 1;
    private static readonly object Gate = new();

    [LibraryImport("msi.dll", EntryPoint = "MsiInstallProductW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint MsiInstallProduct(string package, string commandLine);

    [LibraryImport("msi.dll", EntryPoint = "MsiApplyPatchW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint MsiApplyPatch(string patch, string? installPackage, int installType, string? commandLine);

    [LibraryImport("msi.dll", EntryPoint = "MsiSetInternalUI")]
    private static partial uint MsiSetInternalUI(uint level, nint window);

    /// <summary>Applies <paramref name="patchMsp"/> to an administrative image of the baseline and compares it with one of the target.</summary>
    /// <param name="baselineMsi">The MSI the patch was built against.</param>
    /// <param name="patchMsp">The patch to check.</param>
    /// <param name="targetMsi">The MSI that the patched baseline must equal (files only).</param>
    public static IReadOnlyList<Diagnostic> Validate(string baselineMsi, string patchMsp, string targetMsi)
    {
        string work = Path.Combine(Path.GetTempPath(), "installo-mspv-" + Guid.NewGuid().ToString("N"));
        string patched = Path.Combine(work, "patched"), expected = Path.Combine(work, "expected");
        Directory.CreateDirectory(patched);
        Directory.CreateDirectory(expected);
        try
        {
            uint rc = AdminInstall(baselineMsi, patched);
            if (rc != 0)
            {
                return [Fail(PatchCodes.ValidationUnavailable, Severity.Warning, $"The baseline could not be extracted to an administrative image (error {rc}), so the patch was not validated.")];
            }

            rc = AdminInstall(targetMsi, expected);
            if (rc != 0)
            {
                return [Fail(PatchCodes.ValidationUnavailable, Severity.Warning, $"The target could not be extracted to an administrative image (error {rc}), so the patch was not validated.")];
            }

            rc = ApplyToImage(patchMsp, Path.Combine(patched, Path.GetFileName(baselineMsi)));
            if (rc != 0)
            {
                return [Fail(PatchCodes.ValidationFailed, Severity.Error, $"Windows Installer could not apply the patch to an administrative image of the baseline (error {rc}).")];
            }

            return Compare(patched, expected);
        }
        finally
        {
            try
            {
                Directory.Delete(work, true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>Windows Installer runs one install at a time per machine; error 1618 means another one is active, so wait and retry.</summary>
    private static uint WhileBusy(Func<uint> action)
    {
        const uint installAlreadyRunning = 1618;
        uint rc = action();
        for (int attempt = 0; rc == installAlreadyRunning && attempt < 150; attempt++)
        {
            Thread.Sleep(2000);
            rc = action();
        }

        return rc;
    }

    private static uint ApplyToImage(string patch, string adminMsi)
    {
        lock (Gate)
        {
            uint previous = MsiSetInternalUI(InstallUiLevelNone, 0);
            try
            {
                return WhileBusy(() => MsiApplyPatch(patch, adminMsi, InstallTypeNetworkImage, ""));
            }
            finally
            {
                MsiSetInternalUI(previous, 0);
            }
        }
    }

    /// <summary>Extracts <paramref name="msi"/> to an administrative image in <paramref name="targetDir"/> (no UI, nothing registered). Returns the msi.dll result.</summary>
    internal static uint AdminInstall(string msi, string targetDir)
    {
        lock (Gate)
        {
            uint previous = MsiSetInternalUI(InstallUiLevelNone, 0);
            try
            {
                return WhileBusy(() => MsiInstallProduct(msi, $"ACTION=ADMIN TARGETDIR=\"{targetDir}\" REBOOT=ReallySuppress"));
            }
            finally
            {
                MsiSetInternalUI(previous, 0);
            }
        }
    }

    private static Diagnostic Fail(string code, Severity severity, string message) => new(code, severity, message);

    private static List<Diagnostic> Compare(string patched, string expected)
    {
        var found = new List<Diagnostic>();
        Dictionary<string, string> a = Hashes(patched), b = Hashes(expected);
        foreach ((string path, string hash) in b)
        {
            if (!a.TryGetValue(path, out string? other))
            {
                found.Add(Fail(PatchCodes.ValidationMismatch, Severity.Error, $"After patching, {path} is missing from the image."));
            }
            else if (other != hash)
            {
                found.Add(Fail(PatchCodes.ValidationMismatch, Severity.Error, $"After patching, {path} differs from the file in the target MSI."));
            }
        }

        foreach (string path in a.Keys.Where(p => !b.ContainsKey(p)))
        {
            found.Add(Fail(PatchCodes.ValidationMismatch, Severity.Error, $"After patching, {path} exists but the target MSI does not contain it."));
        }

        return found;
    }

    /// <summary>Relative path to SHA-256 of every file in an image, except the package itself.</summary>
    private static Dictionary<string, string> Hashes(string root)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            if (file.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            map[Path.GetRelativePath(root, file)] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
        }

        return map;
    }
}
