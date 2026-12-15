using System.Text;

namespace Installo.Core.Detect;

/// <summary>What <see cref="PeReader"/> found in the headers of a portable executable.</summary>
/// <param name="Is64Bit">True for PE32+.</param>
/// <param name="Subsystem">Windows subsystem: 2 is GUI, 3 is console.</param>
/// <param name="IsManaged">True when the file has a CLR header (a .NET assembly).</param>
/// <param name="HasSignature">True when the file has an Authenticode certificate table (the presence is checked, not the validity).</param>
/// <param name="Imports">Names of the DLLs in the import table, as written in the file.</param>
internal sealed record PeInfo(bool Is64Bit, int Subsystem, bool IsManaged, bool HasSignature, IReadOnlyList<string> Imports)
{
    /// <summary>True for a Windows GUI program.</summary>
    public bool IsGui => Subsystem == 2;

    /// <summary>True for a console program.</summary>
    public bool IsConsole => Subsystem == 3;
}

/// <summary>
/// Reads the few header fields that the detectors need, without loading the file and without calling Windows. It does not check
/// a signature (that would need WinVerifyTrust): it only tells whether a certificate table exists.
/// </summary>
internal static class PeReader
{
    private const int MaxImports = 512;
    private const int MaxNameLength = 260;

    /// <summary>Reads the headers. Returns null for a file that is not a PE image or cannot be read.</summary>
    public static PeInfo? Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Read(stream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EndOfStreamException)
        {
            return null;
        }
    }

    private static PeInfo? Read(Stream stream)
    {
        using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);
        if (stream.Length < 0x40 || reader.ReadUInt16() != 0x5A4D)
        {
            return null;
        }

        stream.Position = 0x3C;
        var peOffset = reader.ReadUInt32();
        if (peOffset > stream.Length - 24)
        {
            return null;
        }

        stream.Position = peOffset;
        if (reader.ReadUInt32() != 0x00004550)
        {
            return null;
        }

        stream.Position += 2; // machine
        var sectionCount = reader.ReadUInt16();
        stream.Position += 12; // time stamp, symbol table, symbol count
        var optionalSize = reader.ReadUInt16();
        stream.Position += 2; // characteristics
        var optionalStart = stream.Position;
        var magic = reader.ReadUInt16();
        if (magic is not (0x10B or 0x20B) || optionalSize < 96)
        {
            return null;
        }

        var is64 = magic == 0x20B;
        stream.Position = optionalStart + 68;
        var subsystem = reader.ReadUInt16();
        var directoriesOffset = optionalStart + (is64 ? 112 : 96);
        var directoryCount = (int)(optionalSize - (is64 ? 112 : 96)) / 8;
        (uint Rva, uint Size) Directory(int index)
        {
            if (index >= directoryCount)
            {
                return (0, 0);
            }

            stream.Position = directoriesOffset + (index * 8);
            return (reader.ReadUInt32(), reader.ReadUInt32());
        }

        var import = Directory(1);
        var security = Directory(4);
        var clr = Directory(14);

        stream.Position = optionalStart + optionalSize;
        var sections = new List<(uint Rva, uint Span, uint Raw)>();
        for (var i = 0; i < sectionCount && stream.Position + 40 <= stream.Length; i++)
        {
            stream.Position += 8;
            var virtualSize = reader.ReadUInt32();
            var virtualAddress = reader.ReadUInt32();
            var rawSize = reader.ReadUInt32();
            var rawPointer = reader.ReadUInt32();
            stream.Position += 16;
            sections.Add((virtualAddress, Math.Max(virtualSize, rawSize), rawPointer));
        }

        long ToOffset(uint rva)
        {
            foreach (var (start, span, raw) in sections)
            {
                if (rva >= start && rva < start + span)
                {
                    return raw + (rva - start);
                }
            }

            return -1;
        }

        var imports = new List<string>();
        var table = import.Rva == 0 ? -1 : ToOffset(import.Rva);
        for (var i = 0; table >= 0 && imports.Count < MaxImports && table + ((i + 1) * 20L) <= stream.Length; i++)
        {
            stream.Position = table + (i * 20L);
            var descriptor = new uint[5];
            for (var k = 0; k < 5; k++)
            {
                descriptor[k] = reader.ReadUInt32();
            }

            if (descriptor.All(v => v == 0))
            {
                break;
            }

            var nameOffset = ToOffset(descriptor[3]);
            if (nameOffset >= 0 && ReadName(stream, nameOffset) is { Length: > 0 } name)
            {
                imports.Add(name);
            }
        }

        return new PeInfo(is64, subsystem, clr.Rva != 0 && clr.Size != 0, security.Size != 0, imports);
    }

    private static string? ReadName(Stream stream, long offset)
    {
        if (offset >= stream.Length)
        {
            return null;
        }

        stream.Position = offset;
        var builder = new StringBuilder();
        for (var i = 0; i < MaxNameLength; i++)
        {
            var b = stream.ReadByte();
            if (b <= 0)
            {
                break;
            }

            builder.Append((char)b);
        }

        return builder.ToString();
    }
}
