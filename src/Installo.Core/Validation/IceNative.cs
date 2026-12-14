using System.Runtime.InteropServices;

namespace Installo.Core.Validation;

/// <summary>msi.dll entry points needed only for ICE validation. Handles are raw 32-bit MSIHANDLE values closed by the caller.</summary>
internal static unsafe partial class IceNative
{
    internal const nint DbOpenReadOnly = 0;
    internal const nint DbOpenTransact = 1;
    internal const uint OpenPackageNormal = 0;
    internal const uint InstallUiLevelNone = 2;
    internal const uint ErrorFunctionFailed = 1627;
    internal const uint ErrorMoreData = 234;

    // INSTALLLOGMODE filter bits: error, warning, user, info.
    internal const uint FilterMask = 0x2 | 0x4 | 0x8 | 0x10;

    // INSTALLMESSAGE values (already shifted: type >> 24).
    internal const uint MessageError = 0x01;
    internal const uint MessageWarning = 0x02;
    internal const uint MessageUser = 0x03;
    internal const uint MessageInfo = 0x04;

    private const string Dll = "msi.dll";

    [LibraryImport(Dll, EntryPoint = "MsiOpenDatabaseW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint MsiOpenDatabase(string path, nint mode, out uint handle);

    [LibraryImport(Dll, EntryPoint = "MsiDatabaseMergeW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint MsiDatabaseMerge(uint database, uint merge, string? errorTable);

    [LibraryImport(Dll, EntryPoint = "MsiDatabaseCommit")]
    internal static partial uint MsiDatabaseCommit(uint database);

    [LibraryImport(Dll, EntryPoint = "MsiCloseHandle")]
    internal static partial uint MsiCloseHandle(uint handle);

    [LibraryImport(Dll, EntryPoint = "MsiSetInternalUI")]
    internal static partial uint MsiSetInternalUI(uint level, nint* window);

    [LibraryImport(Dll, EntryPoint = "MsiOpenPackageExW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint MsiOpenPackageEx(string path, uint options, out uint handle);

    [LibraryImport(Dll, EntryPoint = "MsiSequenceW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint MsiSequence(uint package, string table, int mode);

    [LibraryImport(Dll, EntryPoint = "MsiSetExternalUIRecord")]
    internal static partial uint MsiSetExternalUIRecord(
        delegate* unmanaged[Stdcall]<nint, uint, uint, int> handler,
        uint filter,
        nint context,
        delegate* unmanaged[Stdcall]<nint, uint, uint, int>* previous);

    [LibraryImport(Dll, EntryPoint = "MsiRecordGetFieldCount")]
    internal static partial uint MsiRecordGetFieldCount(uint record);

    [LibraryImport(Dll, EntryPoint = "MsiRecordIsNull")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool MsiRecordIsNull(uint record, uint field);

    [LibraryImport(Dll, EntryPoint = "MsiFormatRecordW")]
    internal static partial uint MsiFormatRecord(uint install, uint record, char* buffer, ref uint size);

    [LibraryImport(Dll, EntryPoint = "MsiRecordGetStringW")]
    internal static partial uint MsiRecordGetString(uint record, uint field, char* buffer, ref uint size);

    /// <summary>Formats a record (field 0 is the template, [1]..[n] are replaced); null on failure.</summary>
    internal static string? Format(uint record)
    {
        char[] buffer = new char[1024];
        while (true)
        {
            uint size = (uint)buffer.Length;
            uint rc;
            fixed (char* p = buffer)
            {
                rc = MsiFormatRecord(0, record, p, ref size);
            }

            if (rc == 0)
            {
                return new string(buffer, 0, (int)size);
            }

            if (rc != ErrorMoreData)
            {
                return null;
            }

            buffer = new char[size + 1];
        }
    }

    /// <summary>Reads a record field as text; null when the field is null or unreadable.</summary>
    internal static string? GetString(uint record, uint field)
    {
        if (MsiRecordIsNull(record, field))
        {
            return null;
        }

        char[] buffer = new char[512];
        while (true)
        {
            uint size = (uint)buffer.Length;
            uint rc;
            fixed (char* p = buffer)
            {
                rc = MsiRecordGetString(record, field, p, ref size);
            }

            if (rc == 0)
            {
                return new string(buffer, 0, (int)size);
            }

            if (rc != ErrorMoreData)
            {
                return null;
            }

            buffer = new char[size + 1];
        }
    }
}
