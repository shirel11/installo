using System.Reflection.PortableExecutable;
using System.Text;

namespace Installo.Core.Build.CustomActions;

/// <summary>Reads the machine type and the exported function names of a PE file (a native custom action DLL).</summary>
public static class PeExports
{
    /// <summary>IMAGE_FILE_MACHINE_I386.</summary>
    public const ushort MachineX86 = 0x14C;

    /// <summary>IMAGE_FILE_MACHINE_AMD64.</summary>
    public const ushort MachineX64 = 0x8664;

    /// <summary>IMAGE_FILE_MACHINE_ARM64.</summary>
    public const ushort MachineArm64 = 0xAA64;

    /// <summary>IMAGE_FILE_MACHINE_ARM64X (hybrid ARM64X binaries report it in some headers).</summary>
    public const ushort MachineArm64X = 0xA641;

    /// <summary>What <see cref="Read"/> found.</summary>
    /// <param name="Machine">The COFF machine type.</param>
    /// <param name="IsManaged">True when the file has a CLI header (a .NET assembly).</param>
    /// <param name="Exports">Names of the exported functions.</param>
    public sealed record Info(ushort Machine, bool IsManaged, IReadOnlyCollection<string> Exports);

    /// <summary>A readable name for a machine type.</summary>
    public static string MachineName(ushort machine) => machine switch
    {
        MachineX86 => "x86",
        MachineX64 => "x64",
        MachineArm64 or MachineArm64X => "arm64",
        _ => $"machine 0x{machine:X4}",
    };

    /// <summary>Reads a PE file.</summary>
    /// <exception cref="BadImageFormatException">The file is not a valid PE image.</exception>
    public static Info Read(string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        var headers = pe.PEHeaders;
        if (headers.PEHeader is null)
        {
            throw new BadImageFormatException("The file has no optional header.");
        }

        var exports = new HashSet<string>(StringComparer.Ordinal);
        var directory = headers.PEHeader.ExportTableDirectory;
        if (directory.Size > 0 && headers.TryGetDirectoryOffset(directory, out _))
        {
            var image = pe.GetEntireImage().GetContent().ToArray();
            var exportDir = RvaToOffset(headers, directory.RelativeVirtualAddress);
            var count = BitConverter.ToInt32(image.AsSpan(exportDir + 24, 4));
            var names = RvaToOffset(headers, BitConverter.ToInt32(image.AsSpan(exportDir + 32, 4)));
            for (var i = 0; i < count; i++)
            {
                var nameAt = RvaToOffset(headers, BitConverter.ToInt32(image.AsSpan(names + (i * 4), 4)));
                var end = Array.IndexOf(image, (byte)0, nameAt);
                exports.Add(Encoding.ASCII.GetString(image, nameAt, end - nameAt));
            }
        }

        return new Info((ushort)headers.CoffHeader.Machine, headers.CorHeader is not null, exports);
    }

    private static int RvaToOffset(PEHeaders headers, int rva)
    {
        foreach (var section in headers.SectionHeaders)
        {
            if (rva >= section.VirtualAddress && rva < section.VirtualAddress + Math.Max(section.VirtualSize, section.SizeOfRawData))
            {
                return rva - section.VirtualAddress + section.PointerToRawData;
            }
        }

        throw new BadImageFormatException($"RVA 0x{rva:X} is outside every section.");
    }
}
