using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Installo.Core.Cab;

/// <summary>P/Invoke declarations for the cabinet.dll File Decompression Interface.</summary>
internal static unsafe partial class FdiNative
{
    /// <summary>FDINOTIFICATION structure (natural alignment on x64).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Notification
    {
        public int Cb;
        public byte* Psz1;
        public byte* Psz2;
        public byte* Psz3;
        public void* Pv;
        public nint Hf;
        public ushort Date;
        public ushort Time;
        public ushort Attribs;
        public ushort SetId;
        public ushort ICabinet;
        public ushort IFolder;
        public int Fdie;
    }

    internal const int NotifyCabinetInfo = 0;
    internal const int NotifyPartialFile = 1;
    internal const int NotifyCopyFile = 2;
    internal const int NotifyCloseFileInfo = 3;
    internal const int NotifyNextCabinet = 4;
    internal const int NotifyEnumerate = 5;

    [LibraryImport("cabinet.dll")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint FDICreate(
        nint alloc, nint free, nint open, nint read, nint write, nint close, nint seek, int cpuType, FciNative.Erf* perf);

    [LibraryImport("cabinet.dll")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool FDICopy(nint hfdi, byte* cabinetName, byte* cabinetPath, int flags, nint notify, nint decrypt, nint user);

    [LibraryImport("cabinet.dll")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool FDIDestroy(nint hfdi);
}
