using System.Runtime.InteropServices;

namespace Installo.Core.Msi;

/// <summary>Fills a UTF-16 buffer. <paramref name="size"/> is the capacity in, the length (without terminator) out.</summary>
internal unsafe delegate uint StringFetcher(char* buffer, ref uint size);

/// <summary>Mirror of MSIFILEHASHINFO.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MsiFileHashInfo
{
    public uint FileHashInfoSize;
    public uint Data0;
    public uint Data1;
    public uint Data2;
    public uint Data3;
}

/// <summary>Raw msi.dll entry points (W variants). MSIHANDLE is 32-bit, so out/return handles are raw uint and wrapped by <see cref="MsiHandle.FromRaw"/>.</summary>
internal static unsafe partial class NativeMethods
{
    internal const uint ErrorMoreData = 234;
    internal const uint ErrorNoMoreItems = 259;
    internal const uint ErrorFileInvalid = 1006;
    internal const int MsiNullInteger = int.MinValue;

    // MSIDBOPEN_* persist modes (passed as pointer-sized constants).
    internal const nint DbOpenReadOnly = 0;
    internal const nint DbOpenTransact = 1;
    internal const nint DbOpenCreate = 3;

    // Summary information variant types.
    internal const uint VtEmpty = 0;
    internal const uint VtI2 = 2;
    internal const uint VtI4 = 3;
    internal const uint VtLpstr = 30;
    internal const uint VtFileTime = 64;

    private const string Dll = "msi.dll";

    [LibraryImport(Dll, EntryPoint = "MsiOpenDatabaseW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint MsiOpenDatabase(string databasePath, nint persist, out uint database);

    [LibraryImport(Dll, EntryPoint = "MsiDatabaseOpenViewW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint MsiDatabaseOpenView(MsiHandle database, string query, out uint view);

    [LibraryImport(Dll, EntryPoint = "MsiViewExecute")]
    internal static partial uint MsiViewExecute(MsiHandle view, MsiHandle record);

    [LibraryImport(Dll, EntryPoint = "MsiViewExecute")]
    internal static partial uint MsiViewExecuteNoRecord(MsiHandle view, uint record);

    [LibraryImport(Dll, EntryPoint = "MsiViewFetch")]
    internal static partial uint MsiViewFetch(MsiHandle view, out uint record);

    [LibraryImport(Dll, EntryPoint = "MsiViewClose")]
    internal static partial uint MsiViewClose(MsiHandle view);

    [LibraryImport(Dll, EntryPoint = "MsiCreateRecord")]
    internal static partial uint MsiCreateRecord(uint parameters);

    [LibraryImport(Dll, EntryPoint = "MsiRecordSetStringW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint MsiRecordSetString(MsiHandle record, uint field, string? value);

    [LibraryImport(Dll, EntryPoint = "MsiRecordSetInteger")]
    internal static partial uint MsiRecordSetInteger(MsiHandle record, uint field, int value);

    [LibraryImport(Dll, EntryPoint = "MsiRecordSetStreamW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint MsiRecordSetStream(MsiHandle record, uint field, string filePath);

    [LibraryImport(Dll, EntryPoint = "MsiRecordGetStringW")]
    internal static partial uint MsiRecordGetString(MsiHandle record, uint field, char* buffer, ref uint size);

    [LibraryImport(Dll, EntryPoint = "MsiRecordGetInteger")]
    internal static partial int MsiRecordGetInteger(MsiHandle record, uint field);

    [LibraryImport(Dll, EntryPoint = "MsiRecordIsNull")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool MsiRecordIsNull(MsiHandle record, uint field);

    [LibraryImport(Dll, EntryPoint = "MsiRecordGetFieldCount")]
    internal static partial uint MsiRecordGetFieldCount(MsiHandle record);

    [LibraryImport(Dll, EntryPoint = "MsiRecordReadStream")]
    internal static partial uint MsiRecordReadStream(MsiHandle record, uint field, byte* buffer, ref uint size);

    [LibraryImport(Dll, EntryPoint = "MsiDatabaseCommit")]
    internal static partial uint MsiDatabaseCommit(MsiHandle database);

    [LibraryImport(Dll, EntryPoint = "MsiCloseHandle")]
    internal static partial uint MsiCloseHandle(uint handle);

    [LibraryImport(Dll, EntryPoint = "MsiGetSummaryInformationW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint MsiGetSummaryInformation(MsiHandle database, string? databasePath, uint updateCount, out uint summary);

    [LibraryImport(Dll, EntryPoint = "MsiSummaryInfoSetPropertyW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint MsiSummaryInfoSetProperty(MsiHandle summary, uint propertyId, uint dataType, int intValue, long* fileTime, string? value);

    [LibraryImport(Dll, EntryPoint = "MsiSummaryInfoGetPropertyW")]
    internal static partial uint MsiSummaryInfoGetProperty(MsiHandle summary, uint propertyId, out uint dataType, out int intValue, long* fileTime, char* buffer, ref uint size);

    [LibraryImport(Dll, EntryPoint = "MsiSummaryInfoPersist")]
    internal static partial uint MsiSummaryInfoPersist(MsiHandle summary);

    [LibraryImport(Dll, EntryPoint = "MsiGetLastErrorRecord")]
    internal static partial uint MsiGetLastErrorRecord();

    [LibraryImport(Dll, EntryPoint = "MsiFormatRecordW")]
    internal static partial uint MsiFormatRecord(uint installHandle, MsiHandle record, char* buffer, ref uint size);

    [LibraryImport(Dll, EntryPoint = "MsiDatabaseImportW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint MsiDatabaseImport(MsiHandle database, string folderPath, string fileName);

    [LibraryImport(Dll, EntryPoint = "MsiDatabaseExportW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint MsiDatabaseExport(MsiHandle database, string tableName, string folderPath, string fileName);

    [LibraryImport(Dll, EntryPoint = "MsiGetFileVersionW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint MsiGetFileVersion(string filePath, char* versionBuffer, ref uint versionSize, char* languageBuffer, ref uint languageSize);

    [LibraryImport(Dll, EntryPoint = "MsiGetFileHashW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint MsiGetFileHash(string filePath, uint options, ref MsiFileHashInfo hash);

    [LibraryImport(Dll, EntryPoint = "MsiDatabaseGetPrimaryKeysW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint MsiDatabaseGetPrimaryKeys(MsiHandle database, string tableName, out uint record);

    [LibraryImport(Dll, EntryPoint = "MsiDatabaseIsTablePersistentW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int MsiDatabaseIsTablePersistent(MsiHandle database, string tableName);

    /// <summary>Reads a string with the usual grow-and-retry on ERROR_MORE_DATA. Returns the native result code.</summary>
    internal static uint TryReadString(StringFetcher fetch, out string? value)
    {
        char[] buffer = new char[256];
        while (true)
        {
            uint size = (uint)buffer.Length;
            uint rc;
            fixed (char* p = buffer)
            {
                rc = fetch(p, ref size);
            }

            if (rc == 0)
            {
                value = new string(buffer, 0, (int)size);
                return 0;
            }

            if (rc == ErrorMoreData)
            {
                buffer = new char[size + 1];
                continue;
            }

            value = null;
            return rc;
        }
    }

    /// <summary>Like <see cref="TryReadString"/> but throws <see cref="MsiException"/> on failure.</summary>
    internal static string ReadString(StringFetcher fetch, string operation)
    {
        uint rc = TryReadString(fetch, out string? value);
        MsiException.ThrowIfFailed(rc, operation);
        return value!;
    }
}
