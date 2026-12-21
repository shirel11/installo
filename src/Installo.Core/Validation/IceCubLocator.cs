using System.Diagnostics;
using Installo.Core.Msi;

namespace Installo.Core.Validation;

/// <summary>Finds darice.cub: environment variable, Windows SDK, cache, or extraction from MsiVal2 without installing it.</summary>
internal static class IceCubLocator
{
    internal const string EnvironmentVariable = "INSTALLO_DARICE_CUB";
    private const string CubName = "darice.cub";

    /// <summary>Environment variable with the full path of mergemod.cub (the merge module ICE rules).</summary>
    internal const string MergeModuleEnvironmentVariable = "INSTALLO_MERGEMOD_CUB";

    /// <summary>Returns the path of darice.cub or throws <see cref="FileNotFoundException"/> with instructions.</summary>
    internal static string Locate() => Locate(CubName, EnvironmentVariable);

    /// <summary>Returns the path of mergemod.cub (ICE rules for merge modules), found like darice.cub, or throws <see cref="FileNotFoundException"/>.</summary>
    internal static string LocateMergeModule() => Locate("mergemod.cub", MergeModuleEnvironmentVariable);

    private static string Locate(string cubName, string environmentVariable)
    {
        string? env = Environment.GetEnvironmentVariable(environmentVariable);
        if (!string.IsNullOrWhiteSpace(env))
        {
            return File.Exists(env)
                ? env
                : throw new FileNotFoundException($"{environmentVariable} points to a file that does not exist: {env}", env);
        }

        string? kits = KitsBin();
        if (kits is not null)
        {
            foreach (string found in FindExtracted(kits, cubName))
            {
                return found;
            }
        }

        string cache = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Installo", "cache", cubName);
        if (File.Exists(cache))
        {
            return cache;
        }

        string? msi = kits is null ? null : FindMsiVal2(kits);
        if (msi is not null && TryExtract(msi, cache, cubName))
        {
            return cache;
        }

        throw new FileNotFoundException(
            $"{cubName} was not found. Install the Windows SDK component \"MSI Tools\" or set the {environmentVariable} environment variable to the full path of {cubName}.",
            cubName);
    }

    internal static string? KitsBin()
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string bin = Path.Combine(root, "Windows Kits", "10", "bin");
        return Directory.Exists(bin) ? bin : null;
    }

    private static IEnumerable<string> FindExtracted(string bin, string cubName)
    {
        foreach (string version in VersionDirs(bin))
        {
            foreach (string candidate in new[]
            {
                Path.Combine(version, "x86", cubName),
                Path.Combine(version, "Msi", cubName),
            })
            {
                if (File.Exists(candidate))
                {
                    yield return candidate;
                }
            }
        }

        string msiDir = Path.Combine(Path.GetDirectoryName(bin) ?? bin, "Msi", cubName);
        if (File.Exists(msiDir))
        {
            yield return msiDir;
        }
    }

    private static string? FindMsiVal2(string bin)
    {
        foreach (string version in VersionDirs(bin))
        {
            string candidate = Path.Combine(version, "x86", "MsiVal2-x86_en-us.msi");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Version folders under the SDK bin directory, newest first.</summary>
    internal static IEnumerable<string> VersionDirs(string bin) =>
        Directory.EnumerateDirectories(bin)
            .Select(d => (Dir: d, Version: Version.TryParse(Path.GetFileName(d), out Version? v) ? v : null))
            .Where(x => x.Version is not null)
            .OrderByDescending(x => x.Version)
            .Select(x => x.Dir);

    private static bool TryExtract(string msiPath, string destination, string cubName)
    {
        string work = Path.Combine(Path.GetTempPath(), "installo-cub-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string cabPath = Path.Combine(work, "data.cab");
            string? fileKey;
            using (MsiDatabase db = MsiDatabase.OpenReadOnly(msiPath))
            {
                fileKey = FindFileKey(db, cubName);
                if (fileKey is null || !WriteCabinet(db, msiPath, cabPath))
                {
                    return false;
                }
            }

            string outDir = Path.Combine(work, "out");
            Directory.CreateDirectory(outDir);
            var psi = new ProcessStartInfo("expand.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add(cabPath);
            psi.ArgumentList.Add("-F:" + fileKey);
            psi.ArgumentList.Add(outDir);
            using Process process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start expand.exe.");
            process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            process.WaitForExit();

            string extracted = Path.Combine(outDir, fileKey);
            if (process.ExitCode != 0 || !File.Exists(extracted))
            {
                return false;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            try
            {
                File.Move(extracted, destination, overwrite: true);
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && File.Exists(destination))
            {
                // Another caller extracted the same file first and may have it open: use that copy.
            }

            return true;
        }
        catch (MsiException)
        {
            return false;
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

    private static string? FindFileKey(MsiDatabase db, string cubName)
    {
        foreach (MsiRecord row in db.Query("SELECT `File`, `FileName` FROM `File`"))
        {
            using (row)
            {
                string name = row.GetString(2) ?? string.Empty;
                string longName = name.Contains('|') ? name[(name.IndexOf('|') + 1)..] : name;
                if (string.Equals(longName, cubName, StringComparison.OrdinalIgnoreCase))
                {
                    return row.GetString(1);
                }
            }
        }

        return null;
    }

    private static bool WriteCabinet(MsiDatabase db, string msiPath, string cabPath)
    {
        string? cabinet = null;
        foreach (MsiRecord row in db.Query("SELECT `Cabinet` FROM `Media`"))
        {
            using (row)
            {
                string? name = row.GetString(1);
                if (!string.IsNullOrEmpty(name))
                {
                    cabinet = name;
                    break;
                }
            }
        }

        if (cabinet is null)
        {
            return false;
        }

        if (cabinet.StartsWith('#'))
        {
            foreach (MsiRecord row in db.Query("SELECT `Data` FROM `_Streams` WHERE `Name` = ?", cabinet[1..]))
            {
                using (row)
                {
                    File.WriteAllBytes(cabPath, row.ReadStream(1));
                    return true;
                }
            }

            return false;
        }

        string external = Path.Combine(Path.GetDirectoryName(msiPath)!, cabinet);
        if (!File.Exists(external))
        {
            return false;
        }

        File.Copy(external, cabPath, true);
        return true;
    }
}
