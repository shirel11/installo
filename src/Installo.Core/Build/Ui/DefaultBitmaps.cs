using System.Buffers.Binary;

namespace Installo.Core.Build.Ui;

/// <summary>
/// Generates the default dialog images as 24-bit BMP files without System.Drawing.
/// A 370x44 dialog-unit banner is 493x58 pixels and the 370x234 welcome area is 493x312 pixels.
/// </summary>
public static class DefaultBitmaps
{
    /// <summary>Banner width in pixels.</summary>
    public const int BannerWidth = 493;

    /// <summary>Banner height in pixels.</summary>
    public const int BannerHeight = 58;

    /// <summary>Welcome image width in pixels.</summary>
    public const int DialogWidth = 493;

    /// <summary>Welcome image height in pixels.</summary>
    public const int DialogHeight = 312;

    private const int PanelWidth = 219; // 164 dialog units: the left panel of the welcome image.

    private static readonly (byte R, byte G, byte B) Accent = (0x00, 0x67, 0xC0);

    /// <summary>White banner with a thin accent bar on the leading edge (the right edge when <paramref name="rtl"/>).</summary>
    public static byte[] Banner(bool rtl = false) =>
        Render(BannerWidth, BannerHeight, (x, y) =>
        {
            int edge = rtl ? BannerWidth - 1 - x : x;
            return edge < 5 ? Accent : (byte.MaxValue, byte.MaxValue, byte.MaxValue);
        });

    /// <summary>Light gray side panel with an accent bar, and a white content area. Mirrored when <paramref name="rtl"/>.</summary>
    public static byte[] Welcome(bool rtl = false) =>
        Render(DialogWidth, DialogHeight, (x, y) =>
        {
            int edge = rtl ? DialogWidth - 1 - x : x;
            if (edge >= PanelWidth)
            {
                return (byte.MaxValue, byte.MaxValue, byte.MaxValue);
            }

            if (edge < 8)
            {
                return Accent;
            }

            // A short accent dash near the top and a very soft vertical gradient.
            if (y >= 40 && y < 44 && edge >= 28 && edge < 100)
            {
                return Accent;
            }

            byte shade = (byte)(247 - (11 * y / DialogHeight));
            return (shade, shade, shade);
        });

    private static byte[] Render(int width, int height, Func<int, int, (byte R, byte G, byte B)> pixel)
    {
        const int headerSize = 54;
        int rowSize = ((width * 3) + 3) & ~3;
        int dataSize = rowSize * height;
        byte[] bmp = new byte[headerSize + dataSize];

        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(2), bmp.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10), headerSize);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(18), width);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(22), height); // positive: rows are stored bottom up
        BinaryPrimitives.WriteInt16LittleEndian(bmp.AsSpan(26), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bmp.AsSpan(28), 24);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(34), dataSize);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(38), 2835);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(42), 2835);

        for (int y = 0; y < height; y++)
        {
            int offset = headerSize + ((height - 1 - y) * rowSize);
            for (int x = 0; x < width; x++)
            {
                var (r, g, b) = pixel(x, y);
                bmp[offset++] = b;
                bmp[offset++] = g;
                bmp[offset++] = r;
            }
        }

        return bmp;
    }
}
