using System.Runtime.InteropServices;
using System.Text;

namespace Installo.Core.Cab;

/// <summary>
/// Builds a single cabinet (.cab) with the Windows File Compression Interface (cabinet.dll).
/// Output is deterministic: files are stored in the order they were added, with a fixed
/// timestamp (1980-01-01 00:00) and normal attributes, so identical inputs give identical bytes.
/// </summary>
/// <remarks>
/// A cabinet cannot exceed 2 GB (0x7FFFFFFF bytes). Spanning across several cabinets is not
/// supported; <see cref="Build"/> throws <see cref="CabinetException"/> when the input is too large.
/// </remarks>
public sealed class CabinetBuilder
{
    /// <summary>Largest supported cabinet size in bytes (2 GB minus one).</summary>
    public const long MaxCabinetSize = 0x7FFFFFFF;

    /// <summary>Largest number of files in one cabinet (the file count of the cabinet header is 16 bits).</summary>
    public const int MaxFiles = 65535;

    private const uint FolderThreshold = 0x40000000;
    private const int MaxNameLength = 255;

    private readonly List<(string Source, string Name)> _entries = [];
    private readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Says why <paramref name="fileCount"/> files of <paramref name="totalBytes"/> bytes (uncompressed) do not fit in
    /// one cabinet, or returns null when they do.
    /// </summary>
    public static string? DescribeLimitProblem(long totalBytes, int fileCount)
    {
        if (fileCount > MaxFiles)
            return $"The input has {fileCount} files, which exceeds the limit of {MaxFiles} files per cabinet.";
        // Allow for headers and per-file records on top of stored data.
        if (totalBytes + 1024L + 64L * fileCount > MaxCabinetSize)
            return $"The input is {totalBytes} bytes, which exceeds the 2 GB cabinet limit ({MaxCabinetSize} bytes).";
        return null;
    }

    /// <summary>Number of files added so far.</summary>
    public int Count => _entries.Count;

    /// <summary>
    /// Adds a file. <paramref name="nameInCabinet"/> is the name stored in the cabinet, which is the
    /// MSI File table key: ASCII only, unique (case-insensitive), at most 255 characters (MSI keys are at most 72).
    /// </summary>
    /// <exception cref="FileNotFoundException">The source file does not exist.</exception>
    /// <exception cref="ArgumentException">The name is empty, not ASCII, too long or a duplicate.</exception>
    public void Add(string sourcePath, string nameInCabinet)
    {
        ArgumentException.ThrowIfNullOrEmpty(sourcePath);
        ArgumentException.ThrowIfNullOrEmpty(nameInCabinet);
        if (nameInCabinet.Length > MaxNameLength)
            throw new ArgumentException($"Cabinet file name '{nameInCabinet}' is longer than {MaxNameLength} characters.", nameof(nameInCabinet));
        foreach (char c in nameInCabinet)
        {
            if (c < 0x20 || c > 0x7E)
                throw new ArgumentException($"Cabinet file name '{nameInCabinet}' must contain printable ASCII characters only.", nameof(nameInCabinet));
        }
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException($"Source file for cabinet entry '{nameInCabinet}' was not found: {sourcePath}", sourcePath);
        if (!_names.Add(nameInCabinet))
            throw new ArgumentException($"Cabinet file name '{nameInCabinet}' was already added.", nameof(nameInCabinet));
        _entries.Add((Path.GetFullPath(sourcePath), nameInCabinet));
    }

    /// <summary>Writes the cabinet to <paramref name="cabPath"/>, replacing any existing file.</summary>
    /// <exception cref="CabinetException">FCI failed or the input exceeds the 2 GB or 65535 files cabinet limit.</exception>
    /// <exception cref="FileNotFoundException">A source file disappeared after it was added.</exception>
    /// <exception cref="OperationCanceledException">Cancelled; no cabinet file is left.</exception>
    public unsafe void Build(string cabPath, CabCompression compression = CabCompression.Mszip, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(cabPath);
        if (_entries.Count == 0)
            throw new InvalidOperationException("A cabinet needs at least one file.");

        long total = 0;
        foreach (var (source, name) in _entries)
        {
            var info = new FileInfo(source);
            if (!info.Exists)
                throw new FileNotFoundException($"Source file for cabinet entry '{name}' was not found: {source}", source);
            total += info.Length;
        }
        if (DescribeLimitProblem(total, _entries.Count) is { } problem)
            throw new CabinetException(problem);

        ushort tcomp = compression switch
        {
            CabCompression.None => 0,
            CabCompression.Mszip => 1,
            CabCompression.Lzx21 => (ushort)(3 | (21 << 8)),
            _ => throw new ArgumentOutOfRangeException(nameof(compression)),
        };

        cancellationToken.ThrowIfCancellationRequested();
        string fullCabPath = Path.GetFullPath(cabPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullCabPath)!);
        if (File.Exists(fullCabPath)) File.Delete(fullCabPath);

        string tempDir = Path.Combine(Path.GetTempPath(), "installo-cab-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        var session = new FciSession(tempDir, cancellationToken);
        const string VirtualCab = "installo.cab";
        session.MapName(VirtualCab, fullCabPath);

        var gch = GCHandle.Alloc(session);
        var erf = (FciNative.Erf*)NativeMemory.AllocZeroed((nuint)sizeof(FciNative.Erf));
        nint hfci = 0;
        bool ok = false;
        try
        {
            var ccab = new FciNative.Ccab
            {
                Cb = (uint)MaxCabinetSize,
                CbFolderThresh = FolderThreshold,
                ICab = 0,
                IDisk = 0,
                SetId = 0x1A57,
            };
            CopyAscii(VirtualCab, ccab.SzCab, 256);

            nint pv = GCHandle.ToIntPtr(gch);
            hfci = FciNative.FCICreate(
                erf,
                (nint)(delegate* unmanaged[Cdecl]<FciNative.Ccab*, byte*, int, int, nint, int>)&FciSession.FilePlaced,
                (nint)(delegate* unmanaged[Cdecl]<uint, nint>)&FciSession.Alloc,
                (nint)(delegate* unmanaged[Cdecl]<void*, void>)&FciSession.Free,
                (nint)(delegate* unmanaged[Cdecl]<byte*, int, int, int*, nint, nint>)&FciSession.Open,
                (nint)(delegate* unmanaged[Cdecl]<nint, byte*, uint, int*, nint, uint>)&FciSession.Read,
                (nint)(delegate* unmanaged[Cdecl]<nint, byte*, uint, int*, nint, uint>)&FciSession.Write,
                (nint)(delegate* unmanaged[Cdecl]<nint, int*, nint, int>)&FciSession.Close,
                (nint)(delegate* unmanaged[Cdecl]<nint, int, int, int*, nint, int>)&FciSession.Seek,
                (nint)(delegate* unmanaged[Cdecl]<byte*, int*, nint, int>)&FciSession.Delete,
                (nint)(delegate* unmanaged[Cdecl]<byte*, int, nint, int>)&FciSession.GetTempFile,
                &ccab,
                pv);
            if (hfci == 0) throw Failure("FCICreate", erf, session);

            nint getNext = (nint)(delegate* unmanaged[Cdecl]<FciNative.Ccab*, uint, nint, int>)&FciSession.GetNextCabinet;
            nint status = (nint)(delegate* unmanaged[Cdecl]<uint, uint, uint, nint, int>)&FciSession.Status;
            nint getOpenInfo = (nint)(delegate* unmanaged[Cdecl]<byte*, ushort*, ushort*, ushort*, int*, nint, nint>)&FciSession.GetOpenInfo;

            for (int i = 0; i < _entries.Count; i++)
            {
                string virtualSource = "src" + i;
                session.MapName(virtualSource, _entries[i].Source);
                byte[] src = Encoding.ASCII.GetBytes(virtualSource + "\0");
                byte[] name = Encoding.ASCII.GetBytes(_entries[i].Name + "\0");
                bool added;
                fixed (byte* ps = src)
                fixed (byte* pn = name)
                    added = FciNative.FCIAddFile(hfci, ps, pn, false, getNext, status, getOpenInfo, tcomp);
                if (!added) throw Failure($"FCIAddFile('{_entries[i].Name}')", erf, session);
            }

            if (!FciNative.FCIFlushCabinet(hfci, false, getNext, status))
                throw Failure("FCIFlushCabinet", erf, session);
            if (!FciNative.FCIDestroy(hfci))
            {
                hfci = 0;
                throw Failure("FCIDestroy", erf, session);
            }
            hfci = 0;
            ok = true;
        }
        catch (CabinetException) when (cancellationToken.IsCancellationRequested)
        {
            // FCI stops because a callback refused to read; report the cancel, not an FCI error.
            throw new OperationCanceledException(cancellationToken);
        }
        finally
        {
            if (hfci != 0) FciNative.FCIDestroy(hfci);
            session.CloseAll();
            gch.Free();
            NativeMemory.Free(erf);
            try { Directory.Delete(tempDir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            if (!ok)
            {
                try { File.Delete(fullCabPath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    private static unsafe CabinetException Failure(string operation, FciNative.Erf* erf, FciSession session)
    {
        string detail = session.Error is { } e ? $" ({e.GetType().Name}: {e.Message})" : "";
        return new CabinetException(
            $"{operation} failed: FCI error {erf->Oper}, system/CRT error {erf->Type}{detail}.",
            erf->Oper, erf->Type, session.Error);
    }

    private static unsafe void CopyAscii(string value, byte* destination, int size)
    {
        var bytes = Encoding.ASCII.GetBytes(value);
        if (bytes.Length >= size) throw new ArgumentException("Value too long.");
        for (int i = 0; i < bytes.Length; i++) destination[i] = bytes[i];
        destination[bytes.Length] = 0;
    }
}
