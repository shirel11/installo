using System.Text;

namespace Installo.Core.Tests.Detect;

/// <summary>Writes the smallest PE32+ file that has the headers the detectors read: a subsystem, an import table, an optional certificate table entry and an optional CLR header entry. The file is not runnable.</summary>
internal static class PeBuilder
{
    public const int Gui = 2;
    public const int Console = 3;

    public static void Write(string path, int subsystem = Gui, IReadOnlyList<string>? imports = null, bool signed = false, bool managed = false)
    {
        imports ??= [];
        const int headerEnd = 0x200;
        var optionalSize = 112 + (16 * 8);
        var bytes = new byte[headerEnd + 0x400];
        void U16(int offset, int value) => BitConverter.GetBytes((ushort)value).CopyTo(bytes, offset);
        void U32(int offset, uint value) => BitConverter.GetBytes(value).CopyTo(bytes, offset);

        bytes[0] = (byte)'M';
        bytes[1] = (byte)'Z';
        U32(0x3C, 0x40);
        U32(0x40, 0x00004550);
        U16(0x44 + 2, 1); // one section
        U16(0x44 + 16, optionalSize);
        var optional = 0x44 + 20;
        U16(optional, 0x20B);
        U16(optional + 68, subsystem);
        U32(optional + 108, 16);
        var directories = optional + 112;
        const uint sectionRva = 0x1000;
        var descriptorBytes = (uint)((imports.Count + 1) * 20);
        U32(directories + 8, sectionRva);
        U32(directories + 12, descriptorBytes);
        if (signed)
        {
            U32(directories + 32, 0x300);
            U32(directories + 36, 8);
        }

        if (managed)
        {
            U32(directories + 112, 0x2000);
            U32(directories + 116, 72);
        }

        var section = optional + optionalSize;
        Encoding.ASCII.GetBytes(".idata").CopyTo(bytes, section);
        U32(section + 8, 0x400);
        U32(section + 12, sectionRva);
        U32(section + 16, 0x400);
        U32(section + 20, headerEnd);

        var nameOffset = descriptorBytes;
        for (var i = 0; i < imports.Count; i++)
        {
            U32(headerEnd + (i * 20) + 12, sectionRva + nameOffset);
            Encoding.ASCII.GetBytes(imports[i]).CopyTo(bytes, headerEnd + (int)nameOffset);
            nameOffset += (uint)imports[i].Length + 1;
        }

        File.WriteAllBytes(path, bytes);
    }
}
