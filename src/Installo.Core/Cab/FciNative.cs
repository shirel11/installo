using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Installo.Core.Cab;

/// <summary>P/Invoke declarations for the cabinet.dll File Compression Interface.</summary>
internal static unsafe partial class FciNative
{
    /// <summary>ERF structure: error report filled by FCI.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Erf
    {
        public int Oper;
        public int Type;
        public int IsError;
    }

    /// <summary>CCAB structure: cabinet parameters.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct Ccab
    {
        public uint Cb;
        public uint CbFolderThresh;
        public uint CbReserveCFHeader;
        public uint CbReserveCFFolder;
        public uint CbReserveCFData;
        public int ICab;
        public int IDisk;
        public int FailOnIncompressible;
        public ushort SetId;
        public fixed byte SzDisk[256];
        public fixed byte SzCab[256];
        public fixed byte SzCabPath[256];
    }

    [LibraryImport("cabinet.dll")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint FCICreate(
        Erf* perf, nint filePlaced, nint alloc, nint free, nint open, nint read, nint write,
        nint close, nint seek, nint delete, nint getTempFile, Ccab* pccab, nint pv);

    [LibraryImport("cabinet.dll")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool FCIAddFile(
        nint hfci, byte* sourceFile, byte* fileName, [MarshalAs(UnmanagedType.Bool)] bool execute,
        nint getNextCabinet, nint status, nint getOpenInfo, ushort typeCompress);

    [LibraryImport("cabinet.dll")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool FCIFlushCabinet(
        nint hfci, [MarshalAs(UnmanagedType.Bool)] bool getNextCab, nint getNextCabinet, nint status);

    [LibraryImport("cabinet.dll")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool FCIDestroy(nint hfci);
}
