using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Installo.Core.Cab;

/// <summary>
/// Extracts every file of a cabinet (.cab) to a folder with the Windows File Decompression Interface (cabinet.dll).
/// Files are written under the name stored in the cabinet; for an MSI cabinet that is the File table key.
/// </summary>
/// <remarks>Cabinets that continue in another cabinet are not supported. The extractor is serialized: one extraction runs at a time.</remarks>
public static unsafe class CabinetExtractor
{
    private const string VirtualCabinet = "installo-extract.cab";
    private static readonly object Gate = new();
    private static readonly Dictionary<nint, FileStream> Handles = [];
    private static readonly List<string> Extracted = [];
    private static string s_cabinet = "";
    private static string s_output = "";
    private static nint s_next = 1;
    private static Exception? s_error;
    private static bool s_nextCabinet;

    /// <summary>Extracts all files and returns their names (as stored in the cabinet), in cabinet order.</summary>
    /// <param name="cabinetPath">The .cab file.</param>
    /// <param name="outputDirectory">Folder to write to; created when missing.</param>
    /// <exception cref="CabinetException">The cabinet could not be read or a file could not be written.</exception>
    public static IReadOnlyList<string> Extract(string cabinetPath, string outputDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(cabinetPath);
        ArgumentException.ThrowIfNullOrEmpty(outputDirectory);
        if (!File.Exists(cabinetPath))
        {
            throw new FileNotFoundException("The cabinet was not found.", cabinetPath);
        }

        lock (Gate)
        {
            s_cabinet = Path.GetFullPath(cabinetPath);
            s_output = Path.GetFullPath(outputDirectory);
            s_error = null;
            s_nextCabinet = false;
            Extracted.Clear();
            Directory.CreateDirectory(s_output);

            var erf = (FciNative.Erf*)NativeMemory.AllocZeroed((nuint)sizeof(FciNative.Erf));
            nint hfdi = 0;
            try
            {
                hfdi = FdiNative.FDICreate(
                    (nint)(delegate* unmanaged[Cdecl]<uint, nint>)&Alloc,
                    (nint)(delegate* unmanaged[Cdecl]<void*, void>)&Free,
                    (nint)(delegate* unmanaged[Cdecl]<byte*, int, int, nint>)&Open,
                    (nint)(delegate* unmanaged[Cdecl]<nint, byte*, uint, uint>)&Read,
                    (nint)(delegate* unmanaged[Cdecl]<nint, byte*, uint, uint>)&Write,
                    (nint)(delegate* unmanaged[Cdecl]<nint, int>)&Close,
                    (nint)(delegate* unmanaged[Cdecl]<nint, int, int, int>)&Seek,
                    -1,
                    erf);
                if (hfdi == 0)
                {
                    throw Failure("FDICreate", erf);
                }

                var name = Encoding.ASCII.GetBytes(VirtualCabinet + "\0");
                var path = new byte[] { 0 };
                bool ok;
                fixed (byte* pn = name)
                fixed (byte* pp = path)
                {
                    ok = FdiNative.FDICopy(hfdi, pn, pp, 0, (nint)(delegate* unmanaged[Cdecl]<int, FdiNative.Notification*, nint>)&Notify, 0, 0);
                }

                if (!ok || s_error is not null || s_nextCabinet)
                {
                    throw s_nextCabinet && s_error is null
                        ? new CabinetException("The cabinet continues in another cabinet, which is not supported.")
                        : Failure("FDICopy", erf);
                }

                return Extracted.ToList();
            }
            finally
            {
                if (hfdi != 0)
                {
                    FdiNative.FDIDestroy(hfdi);
                }

                foreach (var stream in Handles.Values)
                {
                    stream.Dispose();
                }

                Handles.Clear();
                NativeMemory.Free(erf);
            }
        }
    }

    private static CabinetException Failure(string operation, FciNative.Erf* erf)
    {
        var detail = s_error is { } e ? $" ({e.GetType().Name}: {e.Message})" : "";
        return new CabinetException($"{operation} failed: FDI error {erf->Oper}, system/CRT error {erf->Type}{detail}.", erf->Oper, erf->Type, s_error);
    }

    private static nint Register(FileStream stream)
    {
        var handle = s_next++;
        Handles[handle] = stream;
        return handle;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint Alloc(uint cb) => (nint)NativeMemory.Alloc(cb == 0 ? 1 : cb);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Free(void* memory) => NativeMemory.Free(memory);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint Open(byte* name, int oflag, int pmode)
    {
        _ = pmode;
        try
        {
            var requested = Marshal.PtrToStringAnsi((nint)name) ?? "";
            var path = requested == VirtualCabinet ? s_cabinet : requested;
            var write = (oflag & 3) != 0 || (oflag & 0x100) != 0;
            return Register(write
                ? new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 4096)
                : new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096));
        }
        catch (Exception ex)
        {
            s_error ??= ex;
            return -1;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint Read(nint hf, byte* memory, uint cb)
    {
        try
        {
            var span = new Span<byte>(memory, (int)cb);
            var stream = Handles[hf];
            var total = 0;
            while (total < span.Length)
            {
                var n = stream.Read(span[total..]);
                if (n == 0)
                {
                    break;
                }

                total += n;
            }

            return (uint)total;
        }
        catch (Exception ex)
        {
            s_error ??= ex;
            return uint.MaxValue;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint Write(nint hf, byte* memory, uint cb)
    {
        try
        {
            Handles[hf].Write(new ReadOnlySpan<byte>(memory, (int)cb));
            return cb;
        }
        catch (Exception ex)
        {
            s_error ??= ex;
            return uint.MaxValue;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Close(nint hf) => CloseHandle(hf) ? 0 : -1;

    private static bool CloseHandle(nint hf)
    {
        if (!Handles.Remove(hf, out var stream))
        {
            return false;
        }

        stream.Dispose();
        return true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Seek(nint hf, int dist, int seekType)
    {
        try
        {
            var origin = seekType switch { 0 => SeekOrigin.Begin, 1 => SeekOrigin.Current, _ => SeekOrigin.End };
            return checked((int)Handles[hf].Seek(dist, origin));
        }
        catch (Exception ex)
        {
            s_error ??= ex;
            return -1;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint Notify(int type, FdiNative.Notification* notification)
    {
        try
        {
            switch (type)
            {
                case FdiNative.NotifyCopyFile:
                {
                    var name = Marshal.PtrToStringAnsi((nint)notification->Psz1) ?? "";
                    if (name.Length == 0 || name != Path.GetFileName(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    {
                        return 0; // skip entries that would leave the output folder
                    }

                    var stream = new FileStream(Path.Combine(s_output, name), FileMode.Create, FileAccess.Write, FileShare.None, 4096);
                    Extracted.Add(name);
                    return Register(stream);
                }

                case FdiNative.NotifyCloseFileInfo:
                    return CloseHandle(notification->Hf) ? 1 : 0;
                case FdiNative.NotifyNextCabinet:
                    s_nextCabinet = true;
                    return -1;
                default:
                    return 0;
            }
        }
        catch (Exception ex)
        {
            s_error ??= ex;
            return -1;
        }
    }
}
