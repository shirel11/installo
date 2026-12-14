using System.Buffers.Binary;
using System.IO.Compression;

namespace Installo.Core.Outputs.Msix;

/// <summary>
/// A small RGBA bitmap with just what the MSIX logos need: reading the largest image of an .ico (PNG or BMP entries),
/// scaling it with an area average, and writing a PNG. No dependency beyond the base class library.
/// </summary>
public sealed class RgbaImage
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Creates an image from straight (not premultiplied) RGBA bytes, row by row from the top.</summary>
    public RgbaImage(int width, int height, byte[] rgba)
    {
        if (width <= 0 || height <= 0 || rgba.Length != width * height * 4)
            throw new ArgumentException("The pixel data does not match the image size.");
        Width = width;
        Height = height;
        Pixels = rgba;
    }

    /// <summary>Width in pixels.</summary>
    public int Width { get; }

    /// <summary>Height in pixels.</summary>
    public int Height { get; }

    /// <summary>Straight RGBA bytes, row by row from the top.</summary>
    public byte[] Pixels { get; }

    /// <summary>A square of one colour, used when there is no usable icon.</summary>
    public static RgbaImage Solid(int size, byte r, byte g, byte b)
    {
        var pixels = new byte[size * size * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = r;
            pixels[i + 1] = g;
            pixels[i + 2] = b;
            pixels[i + 3] = 255;
        }

        return new RgbaImage(size, size, pixels);
    }

    /// <summary>Reads the largest image of an .ico file. Throws <see cref="InvalidDataException"/> or <see cref="NotSupportedException"/> when it cannot.</summary>
    public static RgbaImage ReadLargestIcon(string icoPath)
    {
        var data = File.ReadAllBytes(icoPath);
        if (data.Length < 6 || BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0, 2)) != 0 || BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2, 2)) != 1)
            throw new InvalidDataException("The file is not an .ico file.");

        var count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4, 2));
        (int Width, int Bits, int Offset, int Size)? best = null;
        for (var i = 0; i < count; i++)
        {
            var entry = 6 + i * 16;
            if (entry + 16 > data.Length)
                break;
            var width = data[entry] == 0 ? 256 : data[entry];
            var bits = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(entry + 6, 2));
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(entry + 8, 4));
            var offset = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(entry + 12, 4));
            if (offset < 0 || size <= 0 || offset + size > data.Length)
                continue;
            if (best is null || width > best.Value.Width || (width == best.Value.Width && bits > best.Value.Bits))
                best = (width, bits, offset, size);
        }

        if (best is null)
            throw new InvalidDataException("The .ico file has no readable image.");

        var image = data.AsSpan(best.Value.Offset, best.Value.Size);
        return image.StartsWith(PngSignature) ? DecodePng(image.ToArray()) : DecodeDib(image);
    }

    /// <summary>Returns this image scaled to a square <paramref name="size"/> with an area average (alpha-weighted).</summary>
    public RgbaImage Scale(int size)
    {
        if (Width == size && Height == size)
            return this;

        var output = new byte[size * size * 4];
        var scaleX = (double)Width / size;
        var scaleY = (double)Height / size;
        for (var y = 0; y < size; y++)
        {
            var y0 = y * scaleY;
            var y1 = (y + 1) * scaleY;
            for (var x = 0; x < size; x++)
            {
                var x0 = x * scaleX;
                var x1 = (x + 1) * scaleX;
                double r = 0, g = 0, b = 0, a = 0, total = 0;
                for (var sy = (int)Math.Floor(y0); sy < Math.Min(Height, (int)Math.Ceiling(y1)); sy++)
                {
                    var wy = Math.Min(y1, sy + 1) - Math.Max(y0, sy);
                    for (var sx = (int)Math.Floor(x0); sx < Math.Min(Width, (int)Math.Ceiling(x1)); sx++)
                    {
                        var w = wy * (Math.Min(x1, sx + 1) - Math.Max(x0, sx));
                        var p = (sy * Width + sx) * 4;
                        var alpha = Pixels[p + 3] / 255.0;
                        r += Pixels[p] * alpha * w;
                        g += Pixels[p + 1] * alpha * w;
                        b += Pixels[p + 2] * alpha * w;
                        a += alpha * w;
                        total += w;
                    }
                }

                var o = (y * size + x) * 4;
                if (a > 0)
                {
                    output[o] = (byte)Math.Clamp(Math.Round(r / a), 0, 255);
                    output[o + 1] = (byte)Math.Clamp(Math.Round(g / a), 0, 255);
                    output[o + 2] = (byte)Math.Clamp(Math.Round(b / a), 0, 255);
                }

                output[o + 3] = total > 0 ? (byte)Math.Clamp(Math.Round(a / total * 255), 0, 255) : (byte)0;
            }
        }

        return new RgbaImage(size, size, output);
    }

    /// <summary>Encodes the image as an 8-bit RGBA PNG. The output is deterministic.</summary>
    public byte[] ToPng()
    {
        using var raw = new MemoryStream();
        var stride = Width * 4;
        for (var y = 0; y < Height; y++)
        {
            raw.WriteByte(0); // filter: none
            raw.Write(Pixels, y * stride, stride);
        }

        byte[] compressed;
        using (var packed = new MemoryStream())
        {
            using (var z = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
                z.Write(raw.GetBuffer(), 0, (int)raw.Length);
            compressed = packed.ToArray();
        }

        using var png = new MemoryStream();
        png.Write(PngSignature);
        var header = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(0, 4), (uint)Width);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4, 4), (uint)Height);
        header[8] = 8; // bit depth
        header[9] = 6; // RGBA
        WriteChunk(png, "IHDR", header);
        WriteChunk(png, "IDAT", compressed);
        WriteChunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        var length = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(length, (uint)data.Length);
        stream.Write(length);
        var body = new byte[4 + data.Length];
        for (var i = 0; i < 4; i++)
            body[i] = (byte)type[i];
        data.CopyTo(body, 4);
        stream.Write(body);
        var crc = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(body));
        stream.Write(crc);
    }

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }

        return ~crc;
    }

    /// <summary>Decodes an 8-bit, non-interlaced PNG (grey, RGB, palette, grey+alpha or RGBA).</summary>
    private static RgbaImage DecodePng(byte[] png)
    {
        int width = 0, height = 0, depth = 0, colorType = 0, interlace = 0;
        byte[]? palette = null, transparency = null;
        using var idat = new MemoryStream();
        var pos = 8;
        while (pos + 8 <= png.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(pos, 4));
            var type = System.Text.Encoding.ASCII.GetString(png, pos + 4, 4);
            var body = pos + 8;
            if (length < 0 || body + length > png.Length)
                throw new InvalidDataException("The PNG image inside the .ico is truncated.");
            switch (type)
            {
                case "IHDR":
                    width = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(body, 4));
                    height = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(body + 4, 4));
                    depth = png[body + 8];
                    colorType = png[body + 9];
                    interlace = png[body + 12];
                    break;
                case "PLTE":
                    palette = png.AsSpan(body, length).ToArray();
                    break;
                case "tRNS":
                    transparency = png.AsSpan(body, length).ToArray();
                    break;
                case "IDAT":
                    idat.Write(png, body, length);
                    break;
            }

            pos = body + length + 4;
        }

        if (width <= 0 || height <= 0 || width > 4096 || height > 4096)
            throw new InvalidDataException("The PNG image inside the .ico has an invalid size.");
        if (depth != 8 || interlace != 0 || colorType is not (0 or 2 or 3 or 4 or 6) || (colorType == 3 && palette is null))
            throw new NotSupportedException("Only 8-bit, non-interlaced PNG images are supported inside an .ico.");

        var channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
        var stride = width * channels;
        idat.Position = 0;
        var raw = new byte[(stride + 1) * height];
        using (var z = new ZLibStream(idat, CompressionMode.Decompress))
            z.ReadExactly(raw);

        var rows = new byte[height][];
        var previous = new byte[stride];
        for (var y = 0; y < height; y++)
        {
            var line = raw.AsSpan(y * (stride + 1) + 1, stride).ToArray();
            Unfilter(raw[y * (stride + 1)], line, previous, channels);
            rows[y] = line;
            previous = line;
        }

        var rgba = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var s = x * channels;
                var o = (y * width + x) * 4;
                byte r, g, b, a = 255;
                switch (colorType)
                {
                    case 0:
                        r = g = b = rows[y][s];
                        break;
                    case 2:
                        (r, g, b) = (rows[y][s], rows[y][s + 1], rows[y][s + 2]);
                        break;
                    case 3:
                        var index = rows[y][s];
                        (r, g, b) = (palette![index * 3], palette[index * 3 + 1], palette[index * 3 + 2]);
                        if (transparency is not null && index < transparency.Length)
                            a = transparency[index];
                        break;
                    case 4:
                        r = g = b = rows[y][s];
                        a = rows[y][s + 1];
                        break;
                    default:
                        (r, g, b, a) = (rows[y][s], rows[y][s + 1], rows[y][s + 2], rows[y][s + 3]);
                        break;
                }

                (rgba[o], rgba[o + 1], rgba[o + 2], rgba[o + 3]) = (r, g, b, a);
            }
        }

        return new RgbaImage(width, height, rgba);
    }

    private static void Unfilter(byte filter, byte[] line, byte[] previous, int bpp)
    {
        for (var i = 0; i < line.Length; i++)
        {
            var left = i >= bpp ? line[i - bpp] : 0;
            var up = previous[i];
            var upLeft = i >= bpp ? previous[i - bpp] : 0;
            line[i] = (byte)(line[i] + filter switch
            {
                0 => 0,
                1 => left,
                2 => up,
                3 => (left + up) / 2,
                4 => Paeth(left, up, upLeft),
                _ => throw new InvalidDataException("The PNG image inside the .ico uses an unknown filter."),
            });
        }
    }

    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    /// <summary>Decodes a BMP-style icon image (a DIB without file header; the height covers the colour image and the AND mask).</summary>
    private static RgbaImage DecodeDib(ReadOnlySpan<byte> dib)
    {
        if (dib.Length < 40)
            throw new InvalidDataException("The image inside the .ico is too short.");
        var headerSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(dib[..4]);
        var width = BinaryPrimitives.ReadInt32LittleEndian(dib.Slice(4, 4));
        var height = BinaryPrimitives.ReadInt32LittleEndian(dib.Slice(8, 4)) / 2;
        var bits = BinaryPrimitives.ReadUInt16LittleEndian(dib.Slice(14, 2));
        var compression = BinaryPrimitives.ReadUInt32LittleEndian(dib.Slice(16, 4));
        var colors = (int)BinaryPrimitives.ReadUInt32LittleEndian(dib.Slice(32, 4));
        if (headerSize < 40 || width <= 0 || height <= 0 || width > 4096 || height > 4096)
            throw new InvalidDataException("The image inside the .ico has an invalid size.");
        if (compression != 0 || bits is not (1 or 4 or 8 or 24 or 32))
            throw new NotSupportedException("Only uncompressed 1, 4, 8, 24 and 32 bit images are supported inside an .ico.");

        var paletteCount = bits <= 8 ? (colors == 0 ? 1 << bits : colors) : 0;
        var paletteStart = headerSize;
        var pixelStart = paletteStart + paletteCount * 4;
        var colorStride = (width * bits + 31) / 32 * 4;
        var maskStride = (width + 31) / 32 * 4;
        var maskStart = pixelStart + colorStride * height;
        if (maskStart > dib.Length)
            throw new InvalidDataException("The image inside the .ico is truncated.");

        var rgba = new byte[width * height * 4];
        var anyAlpha = false;
        for (var y = 0; y < height; y++)
        {
            var row = pixelStart + (height - 1 - y) * colorStride;
            for (var x = 0; x < width; x++)
            {
                byte b, g, r, a = 255;
                switch (bits)
                {
                    case 32:
                        (b, g, r, a) = (dib[row + x * 4], dib[row + x * 4 + 1], dib[row + x * 4 + 2], dib[row + x * 4 + 3]);
                        anyAlpha |= a != 0;
                        break;
                    case 24:
                        (b, g, r) = (dib[row + x * 3], dib[row + x * 3 + 1], dib[row + x * 3 + 2]);
                        break;
                    default:
                        var bitIndex = x * bits;
                        var index = (dib[row + bitIndex / 8] >> (8 - bits - bitIndex % 8)) & ((1 << bits) - 1);
                        var p = paletteStart + index * 4;
                        if (index >= paletteCount || p + 3 >= dib.Length)
                            throw new InvalidDataException("The image inside the .ico has a bad palette index.");
                        (b, g, r) = (dib[p], dib[p + 1], dib[p + 2]);
                        break;
                }

                var o = (y * width + x) * 4;
                (rgba[o], rgba[o + 1], rgba[o + 2], rgba[o + 3]) = (r, g, b, a);
            }
        }

        // A 32 bit image without any alpha value, and every image with fewer bits, take transparency from the AND mask.
        if ((bits != 32 || !anyAlpha) && maskStart + maskStride * height <= dib.Length)
        {
            for (var y = 0; y < height; y++)
            {
                var row = maskStart + (height - 1 - y) * maskStride;
                for (var x = 0; x < width; x++)
                {
                    var transparent = (dib[row + x / 8] & (0x80 >> (x % 8))) != 0;
                    rgba[(y * width + x) * 4 + 3] = transparent ? (byte)0 : (byte)255;
                }
            }
        }
        else if (bits == 32 && !anyAlpha)
        {
            for (var i = 3; i < rgba.Length; i += 4)
                rgba[i] = 255;
        }

        return new RgbaImage(width, height, rgba);
    }
}
