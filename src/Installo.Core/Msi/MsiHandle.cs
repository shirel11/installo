using System.Runtime.InteropServices;

namespace Installo.Core.Msi;

/// <summary>Owns an MSI handle (database, view, record, summary information) and closes it with MsiCloseHandle.</summary>
public sealed class MsiHandle : SafeHandle
{
    /// <summary>Creates an invalid handle. Used by the marshaller for out parameters.</summary>
    public MsiHandle() : base(0, true)
    {
    }

    /// <inheritdoc />
    public override bool IsInvalid => handle == 0;

    /// <summary>Wraps a raw 32-bit MSIHANDLE (0 yields an invalid handle).</summary>
    internal static MsiHandle FromRaw(uint raw)
    {
        var h = new MsiHandle();
        h.SetHandle((nint)raw);
        return h;
    }

    /// <summary>The handle value as the 32-bit MSIHANDLE msi.dll expects.</summary>
    internal uint Raw => (uint)handle;

    /// <inheritdoc />
    protected override bool ReleaseHandle() => NativeMethods.MsiCloseHandle((uint)handle) == 0;
}
