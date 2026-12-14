namespace Installo.Core.Msi;

/// <summary>A row of values (1-based fields). Wraps an MSI record handle.</summary>
public sealed class MsiRecord : IDisposable
{
    private readonly MsiHandle _handle;

    internal MsiRecord(MsiHandle handle) => _handle = handle;

    /// <summary>Creates an empty record with <paramref name="fieldCount"/> fields (all null).</summary>
    public static MsiRecord Create(int fieldCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(fieldCount);
        MsiHandle handle = MsiHandle.FromRaw(NativeMethods.MsiCreateRecord((uint)fieldCount));
        if (handle.IsInvalid)
        {
            throw new MsiException(0, "MsiCreateRecord returned no handle.");
        }

        return new MsiRecord(handle);
    }

    internal MsiHandle Handle => _handle;

    /// <summary>Number of fields (field 0 is the format string and is not counted).</summary>
    public int FieldCount => (int)NativeMethods.MsiRecordGetFieldCount(_handle);

    /// <summary>True when the field is null.</summary>
    public bool IsNull(int field) => NativeMethods.MsiRecordIsNull(_handle, (uint)field);

    /// <summary>Returns the field as text, or null when the field is null.</summary>
    public unsafe string? GetString(int field)
    {
        if (IsNull(field))
        {
            return null;
        }

        return NativeMethods.ReadString(
            (char* buffer, ref uint size) => NativeMethods.MsiRecordGetString(_handle, (uint)field, buffer, ref size),
            "MsiRecordGetString");
    }

    /// <summary>Returns the field as an integer, or null when the field is null or not numeric.</summary>
    public int? GetInt32(int field)
    {
        int value = NativeMethods.MsiRecordGetInteger(_handle, (uint)field);
        return value == NativeMethods.MsiNullInteger ? null : value;
    }

    /// <summary>Sets a text field. A null value makes the field null.</summary>
    public void SetString(int field, string? value) =>
        MsiException.ThrowIfFailed(NativeMethods.MsiRecordSetString(_handle, (uint)field, value), "MsiRecordSetString");

    /// <summary>Sets an integer field.</summary>
    public void SetInt32(int field, int value) =>
        MsiException.ThrowIfFailed(NativeMethods.MsiRecordSetInteger(_handle, (uint)field, value), "MsiRecordSetInteger");

    /// <summary>Makes the field null.</summary>
    public void SetNull(int field) => SetString(field, null);

    /// <summary>Sets a stream field from a file. The file must remain until the owning statement has executed.</summary>
    public void SetStream(int field, string filePath) =>
        MsiException.ThrowIfFailed(NativeMethods.MsiRecordSetStream(_handle, (uint)field, filePath), "MsiRecordSetStream");

    /// <summary>Reads a whole stream field into memory.</summary>
    public unsafe byte[] ReadStream(int field)
    {
        using var result = new MemoryStream();
        byte[] chunk = new byte[64 * 1024];
        while (true)
        {
            uint size = (uint)chunk.Length;
            uint rc;
            fixed (byte* p = chunk)
            {
                rc = NativeMethods.MsiRecordReadStream(_handle, (uint)field, p, ref size);
            }

            MsiException.ThrowIfFailed(rc, "MsiRecordReadStream");
            if (size == 0)
            {
                return result.ToArray();
            }

            result.Write(chunk, 0, (int)size);
        }
    }

    /// <inheritdoc />
    public void Dispose() => _handle.Dispose();
}
