using Installo.Core.Build;
using Installo.Core.Outputs.Msix;

namespace Installo.Core.Tests.Build;

public sealed class ImageFilesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-img-" + Guid.NewGuid().ToString("N"));

    public ImageFilesTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>A one-image .ico that wraps a PNG (the Vista format), plus a bigger frame to prove the largest one is taken.</summary>
    private string WriteIco(string name)
    {
        var small = RgbaImage.Solid(16, 255, 0, 0).ToPng();
        var large = RgbaImage.Solid(32, 0, 0, 255).ToPng();
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write((ushort)0);
        w.Write((ushort)1);
        w.Write((ushort)2);
        var offset = 6 + 32;
        foreach (var (size, data) in new[] { (16, small), (32, large) })
        {
            w.Write((byte)size);
            w.Write((byte)size);
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write((ushort)1);
            w.Write((ushort)32);
            w.Write(data.Length);
            w.Write(offset);
            offset += data.Length;
        }

        w.Write(small);
        w.Write(large);
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, ms.ToArray());
        return path;
    }

    private string WriteBmp(string name)
    {
        // 2x2 24-bit bitmap.
        var pixels = new byte[] { 0, 0, 255, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 0 };
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write((byte)'B');
        w.Write((byte)'M');
        w.Write(54 + pixels.Length);
        w.Write(0);
        w.Write(54);
        w.Write(40);
        w.Write(2);
        w.Write(2);
        w.Write((ushort)1);
        w.Write((ushort)24);
        w.Write(0);
        w.Write(pixels.Length);
        w.Write(2835);
        w.Write(2835);
        w.Write(0);
        w.Write(0);
        w.Write(pixels);
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, ms.ToArray());
        return path;
    }

    [Fact]
    public void Png_is_kept_as_is_and_the_supported_types_are_listed()
    {
        var png = Path.Combine(_dir, "logo.png");
        File.WriteAllBytes(png, RgbaImage.Solid(8, 1, 2, 3).ToPng());
        Assert.Equal(png, ImageFiles.ToPngPath(png, out var error));
        Assert.Null(error);
        Assert.True(ImageFiles.IsSupported("a.ICO") && ImageFiles.IsSupported("a.jpeg") && ImageFiles.IsSupported("a.jpg") && ImageFiles.IsSupported("a.bmp"));
        Assert.False(ImageFiles.IsSupported("a.gif"));
        Assert.Contains(".ico", ImageFiles.SupportedTypes);
    }

    [Fact]
    public void An_ico_is_converted_to_a_png_of_its_largest_frame()
    {
        var png = ImageFiles.ToPngPath(WriteIco("logo.ico"), out var error);
        Assert.NotNull(png);
        Assert.Null(error);
        var bytes = File.ReadAllBytes(png);
        Assert.True(bytes.AsSpan().StartsWith(PngSignature));
        Assert.Equal(32u, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16, 4)));
    }

    [Fact]
    public void A_bmp_is_converted_to_a_png_and_a_broken_file_gives_a_message()
    {
        var png = ImageFiles.ToPngPath(WriteBmp("logo.bmp"), out var error);
        Assert.NotNull(png);
        Assert.True(File.ReadAllBytes(png).AsSpan().StartsWith(PngSignature));

        var broken = Path.Combine(_dir, "broken.jpg");
        File.WriteAllText(broken, "not an image");
        Assert.Null(ImageFiles.ToPngPath(broken, out error));
        Assert.Contains("broken.jpg", error);
    }
}
