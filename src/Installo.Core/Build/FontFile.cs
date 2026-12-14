using System.Buffers.Binary;
using System.Text;

namespace Installo.Core.Build;

/// <summary>Outline flavour of a font file, which decides the suffix Windows adds to the registered name.</summary>
internal enum FontFlavor
{
    /// <summary>TrueType outlines (suffix "(TrueType)").</summary>
    TrueType,

    /// <summary>OpenType with CFF outlines (suffix "(OpenType)").</summary>
    OpenType,
}

/// <summary>What the builder needs to know about a font file.</summary>
/// <param name="Title">Full font name from the name table (for a collection, the names of all fonts joined with " &amp; ").</param>
/// <param name="Flavor">Outline flavour (of the first font in a collection).</param>
/// <param name="IsCollection">True for a .ttc collection.</param>
internal sealed record FontInfo(string Title, FontFlavor Flavor, bool IsCollection)
{
    /// <summary>Name of the value Windows registers for the font: the title plus the "(TrueType)" or "(OpenType)" suffix.</summary>
    public string RegistryName => Title + (Flavor == FontFlavor.OpenType ? " (OpenType)" : " (TrueType)");
}

/// <summary>Reads the full name of a .ttf, .otf or .ttc file (name table, name id 4).</summary>
internal static class FontFile
{
    private const uint TrueTypeVersion = 0x00010000;
    private const uint TrueTag = 0x74727565;   // 'true'
    private const uint OpenTypeTag = 0x4F54544F;   // 'OTTO'
    private const uint CollectionTag = 0x74746366;   // 'ttcf'
    private const uint NameTag = 0x6E616D65;   // 'name'

    /// <summary>Reads the font. Returns null and sets <paramref name="error"/> when the file is not a usable font.</summary>
    public static FontInfo? Read(string path, out string error)
    {
        byte[] data;
        try
        {
            data = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return null;
        }

        try
        {
            return Parse(data, out error);
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentOutOfRangeException or OverflowException)
        {
            error = "the font tables are damaged.";
            return null;
        }
    }

    internal static FontInfo? Parse(byte[] data, out string error)
    {
        error = "";
        if (data.Length < 12)
        {
            error = "the file is too small to be a font.";
            return null;
        }

        var tag = BinaryPrimitives.ReadUInt32BigEndian(data);
        if (tag == CollectionTag)
        {
            var count = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(8));
            if (count is < 1 or > 64)
            {
                error = "the font collection has an unusable number of fonts.";
                return null;
            }

            var titles = new List<string>();
            var flavor = FontFlavor.TrueType;
            for (var i = 0; i < count; i++)
            {
                var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(12 + (4 * i)));
                var face = ParseFace(data, offset, out error);
                if (face is null)
                {
                    return null;
                }

                if (i == 0)
                {
                    flavor = face.Flavor;
                }

                if (!titles.Contains(face.Title, StringComparer.Ordinal))
                {
                    titles.Add(face.Title);
                }
            }

            return new FontInfo(string.Join(" & ", titles), flavor, true);
        }

        return ParseFace(data, 0, out error);
    }

    private static FontInfo? ParseFace(byte[] data, int offset, out string error)
    {
        error = "";
        var version = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset));
        if (version is not (TrueTypeVersion or TrueTag or OpenTypeTag))
        {
            error = "the file is not a TrueType or OpenType font.";
            return null;
        }

        var tables = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset + 4));
        for (var i = 0; i < tables; i++)
        {
            var entry = offset + 12 + (16 * i);
            if (BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(entry)) != NameTag)
            {
                continue;
            }

            var nameOffset = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(entry + 8));
            var title = ReadName(data, nameOffset);
            if (string.IsNullOrWhiteSpace(title))
            {
                error = "the font has no name in its name table.";
                return null;
            }

            return new FontInfo(title, version == OpenTypeTag ? FontFlavor.OpenType : FontFlavor.TrueType, false);
        }

        error = "the font has no name table.";
        return null;
    }

    private static string? ReadName(byte[] data, int table)
    {
        var count = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(table + 2));
        var strings = table + BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(table + 4));
        string? Find(ushort nameId)
        {
            string? best = null;
            var bestRank = int.MaxValue;
            for (var i = 0; i < count; i++)
            {
                var record = table + 6 + (12 * i);
                var platform = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(record));
                var language = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(record + 4));
                if (BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(record + 6)) != nameId)
                {
                    continue;
                }

                // Windows names in US English first, other Windows names next, Macintosh names last.
                var rank = platform == 3 ? (language == 0x409 ? 0 : 1) : platform == 1 ? 2 : platform == 0 ? 3 : int.MaxValue;
                if (rank >= bestRank)
                {
                    continue;
                }

                var length = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(record + 8));
                var start = strings + BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(record + 10));
                var bytes = data.AsSpan(start, length);
                best = platform is 3 or 0 ? Encoding.BigEndianUnicode.GetString(bytes) : Encoding.Latin1.GetString(bytes);
                bestRank = rank;
            }

            return best?.Trim();
        }

        var full = Find(4);
        if (!string.IsNullOrWhiteSpace(full))
        {
            return full;
        }

        var family = Find(1);
        var style = Find(2);
        return string.IsNullOrWhiteSpace(family) ? null : string.IsNullOrWhiteSpace(style) || style == "Regular" ? family : family + " " + style;
    }
}
