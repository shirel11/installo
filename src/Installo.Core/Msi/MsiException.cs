namespace Installo.Core.Msi;

/// <summary>Raised when an msi.dll call fails. Carries the Win32/MSI error code and the extended error text when available.</summary>
public sealed class MsiException : Exception
{
    /// <summary>Creates the exception.</summary>
    public MsiException(uint errorCode, string message, string? detail = null)
        : base(message)
    {
        ErrorCode = errorCode;
        Detail = detail;
    }

    /// <summary>The Win32 or MSI error code returned by msi.dll (non-zero).</summary>
    public uint ErrorCode { get; }

    /// <summary>Text of the last MSI error record formatted with MsiFormatRecord, or null if none was available.</summary>
    public string? Detail { get; }

    /// <summary>Throws an <see cref="MsiException"/> when <paramref name="result"/> is not ERROR_SUCCESS.</summary>
    internal static void ThrowIfFailed(uint result, string operation)
    {
        if (result != 0)
        {
            throw Create(result, operation);
        }
    }

    internal static MsiException Create(uint result, string operation)
    {
        string? detail = ReadLastErrorText();
        string message = $"{operation} failed with error {result}" + (string.IsNullOrWhiteSpace(detail) ? "." : $": {detail}");
        return new MsiException(result, message, detail);
    }

    private static unsafe string? ReadLastErrorText()
    {
        try
        {
            using MsiHandle record = MsiHandle.FromRaw(NativeMethods.MsiGetLastErrorRecord());
            if (record.IsInvalid)
            {
                return null;
            }

            uint rc = NativeMethods.TryReadString(
                (char* buffer, ref uint size) => NativeMethods.MsiFormatRecord(0, record, buffer, ref size),
                out string? text);
            return rc == 0 ? text : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }
}
