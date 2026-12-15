using System.Runtime.InteropServices;

namespace Installo.Core.Import;

/// <summary>Reads the first icon group of an executable or DLL as the bytes of an .ico file (for previews).</summary>
public static unsafe partial class ExeIconReader
{
    private const uint LoadAsDataFile = 0x02 | 0x20; // LOAD_LIBRARY_AS_DATAFILE | LOAD_LIBRARY_AS_IMAGE_RESOURCE
    private const nint RtIcon = 3;
    private const nint RtGroupIcon = 14;

    [LibraryImport("kernel32.dll", EntryPoint = "LoadLibraryExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint LoadLibraryEx(string file, nint reserved, uint flags);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FreeLibrary(nint module);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumResourceNamesW(nint module, nint type, delegate* unmanaged<nint, nint, nint, nint, int> callback, nint param);

    [LibraryImport("kernel32.dll", EntryPoint = "FindResourceW")]
    private static partial nint FindResource(nint module, nint name, nint type);

    [LibraryImport("kernel32.dll")]
    private static partial nint LoadResource(nint module, nint resource);

    [LibraryImport("kernel32.dll")]
    private static partial nint LockResource(nint data);

    [LibraryImport("kernel32.dll")]
    private static partial uint SizeofResource(nint module, nint resource);

    /// <summary>Returns the .ico bytes, or null when the file cannot be loaded or has no icon.</summary>
    public static byte[]? ReadIco(string path)
    {
        var module = LoadLibraryEx(path, 0, LoadAsDataFile);
        if (module == 0)
        {
            return null;
        }

        try
        {
            nint group = 0;
            EnumResourceNamesW(module, RtGroupIcon, &FirstName, (nint)(&group));
            var dir = group == 0 ? null : Resource(module, group, RtGroupIcon);
            if ((group >> 16) != 0)
            {
                Marshal.FreeHGlobal(group);
            }

            if (dir is null || dir.Length < 6)
            {
                return null;
            }

            // GRPICONDIR: 6-byte header, then 14-byte entries whose last field is the RT_ICON id.
            int count = BitConverter.ToUInt16(dir, 4);
            var images = new List<(byte[] Entry, byte[] Data)>();
            for (var i = 0; i < count && 6 + (i * 14) + 14 <= dir.Length; i++)
            {
                var entry = dir.AsSpan(6 + (i * 14), 14);
                var data = Resource(module, BitConverter.ToUInt16(entry[12..]), RtIcon);
                if (data is not null)
                {
                    images.Add((entry[..12].ToArray(), data));
                }
            }

            if (images.Count == 0)
            {
                return null;
            }

            // ICO: 6-byte header, 16-byte entries (the same 12 bytes plus the offset of the image), then the images.
            using var ico = new MemoryStream();
            using var w = new BinaryWriter(ico);
            w.Write((ushort)0);
            w.Write((ushort)1);
            w.Write((ushort)images.Count);
            var offset = 6 + (16 * images.Count);
            foreach (var (entry, data) in images)
            {
                w.Write(entry[..8]);
                w.Write(data.Length);
                w.Write(offset);
                offset += data.Length;
            }

            foreach (var (_, data) in images)
            {
                w.Write(data);
            }

            return ico.ToArray();
        }
        finally
        {
            FreeLibrary(module);
        }
    }

    [UnmanagedCallersOnly]
    private static int FirstName(nint module, nint type, nint name, nint param)
    {
        // An integer id is kept as is; a string name is only valid during the callback, so it is copied (freed by the caller).
        *(nint*)param = (name >> 16) == 0 ? name : Marshal.StringToHGlobalUni(Marshal.PtrToStringUni(name));
        return 0; // stop after the first group
    }

    private static byte[]? Resource(nint module, nint name, nint type)
    {
        var res = FindResource(module, name, type);
        if (res == 0)
        {
            return null;
        }

        var size = SizeofResource(module, res);
        var ptr = LockResource(LoadResource(module, res));
        if (ptr == 0 || size == 0)
        {
            return null;
        }

        var bytes = new byte[size];
        Marshal.Copy(ptr, bytes, 0, (int)size);
        return bytes;
    }
}
