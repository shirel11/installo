namespace Installo.Core.Msi;

/// <summary>Helpers that read file version and hash data the way Windows Installer expects for the File and MsiFileHash tables.</summary>
public static class FileInfoReader
{
    /// <summary>
    /// Returns the version and language of a file. Both are null when the file has no version resource
    /// (ERROR_FILE_INVALID). The language may be null or empty for files without a language.
    /// </summary>
    public static unsafe (string? Version, string? Language) GetFileVersion(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        char[] version = new char[64];
        char[] language = new char[64];
        while (true)
        {
            uint versionSize = (uint)version.Length;
            uint languageSize = (uint)language.Length;
            uint rc;
            fixed (char* v = version)
            fixed (char* l = language)
            {
                rc = NativeMethods.MsiGetFileVersion(path, v, ref versionSize, l, ref languageSize);
            }

            if (rc == 0)
            {
                string? lang = languageSize == 0 ? null : new string(language, 0, (int)languageSize);
                return (new string(version, 0, (int)versionSize), lang);
            }

            if (rc == NativeMethods.ErrorFileInvalid)
            {
                return (null, null);
            }

            if (rc == NativeMethods.ErrorMoreData)
            {
                version = new char[Math.Max(versionSize + 1, (uint)version.Length)];
                language = new char[Math.Max(languageSize + 1, (uint)language.Length)];
                continue;
            }

            throw MsiException.Create(rc, $"MsiGetFileVersion({path})");
        }
    }

    /// <summary>Returns the four 32-bit hash parts (MSIFILEHASHINFO) for the MsiFileHash table.</summary>
    public static (int Part1, int Part2, int Part3, int Part4) GetFileHash(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var info = new MsiFileHashInfo { FileHashInfoSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MsiFileHashInfo>() };
        MsiException.ThrowIfFailed(NativeMethods.MsiGetFileHash(path, 0, ref info), $"MsiGetFileHash({path})");
        return ((int)info.Data0, (int)info.Data1, (int)info.Data2, (int)info.Data3);
    }
}
