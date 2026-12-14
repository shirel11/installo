using System.Buffers.Binary;

namespace Installo.Core.Bundle;

/// <summary>
/// The setup.exe payload container, version 1. The file is the unsigned native bootstrapper (the stub) followed by:
/// <code>
/// entry*   : u32 nameLength | name (UTF-8) | u64 size | byte[32] sha256 | byte[size] data      (all integers little endian)
/// footer   : u64 containerOffset | u64 manifestOffset | u32 entryCount | u32 0 | "INSTALLO_BUNDLE_V1" (18 ASCII bytes)
/// padding  : zero bytes up to a multiple of 8
/// </code>
/// <c>containerOffset</c> is the file offset of the first entry (the stub length), <c>manifestOffset</c> the offset of the entry
/// named <c>manifest.json</c> (a <see cref="BundleManifest"/>). Entry names: <c>manifest.json</c>, <c>msi/&lt;file&gt;</c>,
/// <c>prereq/&lt;id&gt;/&lt;file&gt;</c>.
/// <para>
/// Locating the footer: the reader finds the end of the data (the start of the Authenticode certificate table when the PE header
/// has one, otherwise the end of the file) and searches the last 64 bytes before it for the magic. A signed bundle therefore
/// keeps working. Authenticode hashes the appended data too, so the data MUST be appended before signing; signing first and
/// appending later invalidates the signature. <see cref="BundleBuilder"/> refuses a stub that is already signed, and the build
/// signs the bundle only after <see cref="BundleBuilder.Build"/> returned.
/// </para>
/// </summary>
public static class BundleFormat
{
    /// <summary>The footer magic.</summary>
    public const string Magic = "INSTALLO_BUNDLE_V1";

    /// <summary>Entry name of the manifest.</summary>
    public const string ManifestName = "manifest.json";

    /// <summary>Size of the footer in bytes (24 bytes of fields plus the magic).</summary>
    public const int FooterSize = 24 + 18;

    /// <summary>How far before the end of the data the reader searches for the magic.</summary>
    internal const int FooterSearchWindow = 64;

    /// <summary>
    /// Returns the end of the container data in a PE file: the start of the certificate table when the file is signed,
    /// otherwise the file length. Returns -1 when the file is not a PE file.
    /// </summary>
    public static long FindDataEnd(Stream file, out bool signed)
    {
        signed = false;
        Span<byte> buf = stackalloc byte[4];
        if (file.Length < 0x40)
        {
            return -1;
        }

        file.Position = 0;
        file.ReadExactly(buf[..2]);
        if (buf[0] != 'M' || buf[1] != 'Z')
        {
            return -1;
        }

        file.Position = 0x3C;
        file.ReadExactly(buf);
        var peOffset = BinaryPrimitives.ReadInt32LittleEndian(buf);
        if (peOffset <= 0 || peOffset + 24 > file.Length)
        {
            return -1;
        }

        file.Position = peOffset;
        file.ReadExactly(buf);
        if (buf[0] != 'P' || buf[1] != 'E' || buf[2] != 0 || buf[3] != 0)
        {
            return -1;
        }

        file.Position = peOffset + 24;
        file.ReadExactly(buf[..2]);
        var magic = BinaryPrimitives.ReadUInt16LittleEndian(buf);
        var dirStart = peOffset + 24 + (magic == 0x20B ? 112 : 96);
        var securityEntry = dirStart + (4 * 8);
        if (securityEntry + 8 > file.Length)
        {
            return -1;
        }

        Span<byte> dir = stackalloc byte[8];
        file.Position = securityEntry;
        file.ReadExactly(dir);
        var offset = BinaryPrimitives.ReadUInt32LittleEndian(dir);
        var size = BinaryPrimitives.ReadUInt32LittleEndian(dir[4..]);
        if (size != 0 && offset != 0)
        {
            signed = true;
            return offset;
        }

        return file.Length;
    }
}

/// <summary>One entry of a bundle container.</summary>
/// <param name="Name">Entry name.</param>
/// <param name="Offset">File offset of the entry header.</param>
/// <param name="DataOffset">File offset of the data.</param>
/// <param name="Size">Data size in bytes.</param>
/// <param name="Sha256">Stored SHA-256.</param>
public sealed record BundleEntry(string Name, long Offset, long DataOffset, long Size, byte[] Sha256);
