using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Installo.Core.Outputs.Msix;

namespace Installo.Core.Build;

/// <summary>
/// Images for the installer UI (logo, image blocks): .png is used as is; .ico (largest frame), .jpg, .jpeg and .bmp are converted to
/// PNG at build time with built-in Windows imaging (GDI+), so the project can use the file the user already has.
/// </summary>
public static partial class ImageFiles
{
    /// <summary>The accepted types, for messages.</summary>
    public const string SupportedTypes = ".png, .ico, .jpg, .jpeg and .bmp";

    private const int GdiPlusOk = 0;
    private static readonly Guid PngEncoder = new("557CF406-1A04-11D3-9A73-0000F81EF32E");
    private static readonly object Gate = new();
    private static bool _started;

    /// <summary>True when the file extension is one of <see cref="SupportedTypes"/>.</summary>
    /// <param name="path">File path or name.</param>
    /// <returns>Whether the type is supported.</returns>
    public static bool IsSupported(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".png" or ".ico" or ".jpg" or ".jpeg" or ".bmp";

    /// <summary>
    /// Returns a .png path for <paramref name="path"/>: the file itself for .png, else a converted copy under the temp folder (named by the
    /// content, so the same image reuses the same file). <paramref name="error"/> says what is wrong when it returns null.
    /// </summary>
    /// <param name="path">Full path of an existing image.</param>
    /// <param name="error">Why the image could not be used.</param>
    /// <returns>The .png path, or null.</returns>
    public static string? ToPngPath(string path, out string? error)
    {
        error = null;
        if (Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        try
        {
            var bytes = File.ReadAllBytes(path);
            var folder = Path.Combine(Path.GetTempPath(), "installo-images");
            Directory.CreateDirectory(folder);
            var target = Path.Combine(folder, Convert.ToHexString(SHA256.HashData(bytes))[..32] + ".png");
            if (!File.Exists(target))
            {
                var png = Path.GetExtension(path).Equals(".ico", StringComparison.OrdinalIgnoreCase) ? RgbaImage.ReadLargestIcon(path).ToPng() : ConvertWithGdiPlus(path, folder);
                var scratch = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(scratch, png);
                File.Move(scratch, target, overwrite: true);
            }

            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or ExternalException)
        {
            error = $"'{Path.GetFileName(path)}' could not be converted to PNG: {ex.Message}";
            return null;
        }
    }

    private static byte[] ConvertWithGdiPlus(string path, string folder)
    {
        EnsureStarted();
        var scratch = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".conv");
        nint image = 0;
        try
        {
            if (GdipLoadImageFromFile(path, out image) != GdiPlusOk)
            {
                throw new InvalidDataException("the file is not a readable image.");
            }

            var encoder = PngEncoder;
            if (GdipSaveImageToFile(image, scratch, ref encoder, 0) != GdiPlusOk)
            {
                throw new InvalidDataException("the image could not be written as PNG.");
            }

            return File.ReadAllBytes(scratch);
        }
        finally
        {
            if (image != 0)
            {
                _ = GdipDisposeImage(image);
            }

            File.Delete(scratch);
        }
    }

    private static void EnsureStarted()
    {
        lock (Gate)
        {
            if (_started)
            {
                return;
            }

            var input = new GdiplusStartupInput { GdiplusVersion = 1 };
            if (GdiplusStartup(out _, ref input, 0) != GdiPlusOk)
            {
                throw new NotSupportedException("Windows imaging (GDI+) is not available.");
            }

            _started = true;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GdiplusStartupInput
    {
        public uint GdiplusVersion;
        public nint DebugEventCallback;
        public int SuppressBackgroundThread;
        public int SuppressExternalCodecs;
    }

    [LibraryImport("gdiplus.dll")]
    private static partial int GdiplusStartup(out nint token, ref GdiplusStartupInput input, nint output);

    [LibraryImport("gdiplus.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GdipLoadImageFromFile(string filename, out nint image);

    [LibraryImport("gdiplus.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GdipSaveImageToFile(nint image, string filename, ref Guid clsidEncoder, nint encoderParams);

    [LibraryImport("gdiplus.dll")]
    private static partial int GdipDisposeImage(nint image);
}
