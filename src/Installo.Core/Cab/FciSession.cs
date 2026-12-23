using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Installo.Core.Cab;

/// <summary>
/// State shared with the FCI callbacks for one cabinet build. Native code only sees small integer
/// handles and ASCII virtual names, so no managed object is ever referenced from native memory
/// except through a pinned-by-GCHandle pointer that lives for the whole operation.
/// </summary>
internal sealed unsafe class FciSession
{
    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);
    private readonly Dictionary<nint, FileStream> _handles = new();
    private nint _nextHandle = 1;
    private int _tempCounter;

    public FciSession(string tempDirectory, CancellationToken cancellationToken = default)
    {
        TempDirectory = tempDirectory;
        CancellationToken = cancellationToken;
    }

    /// <summary>Checked before every read, which makes FCI give up within one block.</summary>
    public CancellationToken CancellationToken { get; }

    public string TempDirectory { get; }

    /// <summary>First managed exception raised inside a callback, if any.</summary>
    public Exception? Error { get; private set; }

    public void MapName(string virtualName, string realPath) => _names[virtualName] = realPath;

    public string NewTempName()
    {
        string virtualName = $"~fci{_tempCounter++}.tmp";
        _names[virtualName] = Path.Combine(TempDirectory, virtualName.TrimStart('~'));
        return virtualName;
    }

    public string Resolve(string name) => _names.TryGetValue(name, out var real) ? real : name;

    public nint Register(FileStream stream)
    {
        nint h = _nextHandle++;
        _handles[h] = stream;
        return h;
    }

    public FileStream Get(nint handle) => _handles[handle];

    public bool Release(nint handle)
    {
        if (!_handles.Remove(handle, out var fs)) return false;
        fs.Dispose();
        return true;
    }

    public void Fail(Exception ex) => Error ??= ex;

    public void CloseAll()
    {
        foreach (var fs in _handles.Values) fs.Dispose();
        _handles.Clear();
    }

    // ---- Callbacks (cdecl). They must never let an exception escape. ----

    internal static FciSession From(nint pv) => (FciSession)GCHandle.FromIntPtr(pv).Target!;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static nint Alloc(uint cb) => (nint)NativeMemory.Alloc(cb == 0 ? 1 : cb);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static void Free(void* memory) => NativeMemory.Free(memory);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static nint Open(byte* name, int oflag, int pmode, int* err, nint pv)
    {
        var s = From(pv);
        try
        {
            string path = s.Resolve(Marshal.PtrToStringAnsi((nint)name)!);
            const int Creat = 0x100, Trunc = 0x200, Excl = 0x400;
            FileAccess access = (oflag & 3) switch { 0 => FileAccess.Read, 1 => FileAccess.Write, _ => FileAccess.ReadWrite };
            FileMode mode;
            if ((oflag & Creat) != 0)
            {
                access = FileAccess.ReadWrite;
                mode = (oflag & Excl) != 0 ? FileMode.CreateNew : (oflag & Trunc) != 0 ? FileMode.Create : FileMode.OpenOrCreate;
            }
            else
            {
                mode = (oflag & Trunc) != 0 ? FileMode.Truncate : FileMode.Open;
            }
            return s.Register(new FileStream(path, mode, access, FileShare.ReadWrite, 4096));
        }
        catch (Exception ex)
        {
            s.Fail(ex);
            *err = 1;
            return -1;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static uint Read(nint hf, byte* memory, uint cb, int* err, nint pv)
    {
        var s = From(pv);
        try
        {
            s.CancellationToken.ThrowIfCancellationRequested();
            var span = new Span<byte>(memory, (int)cb);
            var fs = s.Get(hf);
            int total = 0;
            while (total < span.Length)
            {
                int n = fs.Read(span[total..]);
                if (n == 0) break;
                total += n;
            }
            return (uint)total;
        }
        catch (Exception ex)
        {
            s.Fail(ex);
            *err = 1;
            return uint.MaxValue;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static uint Write(nint hf, byte* memory, uint cb, int* err, nint pv)
    {
        var s = From(pv);
        try
        {
            s.Get(hf).Write(new ReadOnlySpan<byte>(memory, (int)cb));
            return cb;
        }
        catch (Exception ex)
        {
            s.Fail(ex);
            *err = 1;
            return uint.MaxValue;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static int Close(nint hf, int* err, nint pv)
    {
        var s = From(pv);
        try
        {
            if (s.Release(hf)) return 0;
            *err = 1;
            return -1;
        }
        catch (Exception ex)
        {
            s.Fail(ex);
            *err = 1;
            return -1;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static int Seek(nint hf, int dist, int seekType, int* err, nint pv)
    {
        var s = From(pv);
        try
        {
            var origin = seekType switch { 0 => SeekOrigin.Begin, 1 => SeekOrigin.Current, _ => SeekOrigin.End };
            return checked((int)s.Get(hf).Seek(dist, origin));
        }
        catch (Exception ex)
        {
            s.Fail(ex);
            *err = 1;
            return -1;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static int Delete(byte* name, int* err, nint pv)
    {
        var s = From(pv);
        try
        {
            File.Delete(s.Resolve(Marshal.PtrToStringAnsi((nint)name)!));
            return 0;
        }
        catch (Exception ex)
        {
            s.Fail(ex);
            *err = 1;
            return -1;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static int GetTempFile(byte* buffer, int cbBuffer, nint pv)
    {
        var s = From(pv);
        try
        {
            var bytes = System.Text.Encoding.ASCII.GetBytes(s.NewTempName());
            if (bytes.Length + 1 > cbBuffer) return 0;
            bytes.CopyTo(new Span<byte>(buffer, bytes.Length));
            buffer[bytes.Length] = 0;
            return 1;
        }
        catch (Exception ex)
        {
            s.Fail(ex);
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static int FilePlaced(FciNative.Ccab* pccab, byte* file, int cbFile, int continuation, nint pv) => 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static int GetNextCabinet(FciNative.Ccab* pccab, uint cbPrevCab, nint pv)
    {
        // Spanning is not supported: report failure if FCI ever asks for another cabinet.
        From(pv).Fail(new CabinetException("The cabinet would exceed its size limit and spanning is not supported."));
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static int Status(uint typeStatus, uint cb1, uint cb2, nint pv) => 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static nint GetOpenInfo(byte* name, ushort* date, ushort* time, ushort* attribs, int* err, nint pv)
    {
        var s = From(pv);
        try
        {
            // Fixed metadata for deterministic output: 1980-01-01 00:00, normal attributes.
            *date = (1 << 5) | 1;
            *time = 0;
            *attribs = 0;
            string path = s.Resolve(Marshal.PtrToStringAnsi((nint)name)!);
            return s.Register(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096));
        }
        catch (Exception ex)
        {
            s.Fail(ex);
            *err = 1;
            return -1;
        }
    }
}
