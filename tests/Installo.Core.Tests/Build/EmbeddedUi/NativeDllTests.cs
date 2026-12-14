using Installo.Core.Build.EmbeddedUi;

namespace Installo.Core.Tests.Build.EmbeddedUi;

/// <summary>Locates the natively built handler DLLs (src/Native/EmbeddedUi/bin/&lt;arch&gt;/Release).</summary>
internal static class NativeDll
{
    public static string? Find(string arch)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "Native", "EmbeddedUi", "bin", arch, "Release", "InstalloEmbeddedUi.dll");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}

/// <summary>A fact that is reported as skipped (not passed) when the native DLL for <c>arch</c> was not built.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class NativeDllFactAttribute : FactAttribute
{
    public NativeDllFactAttribute(string arch)
    {
        if (NativeDll.Find(arch) is null)
        {
            Skip = $"InstalloEmbeddedUi.dll ({arch}) is not built. Run src/Native/EmbeddedUi/build-native.ps1 first.";
        }
    }
}

public sealed class NativeDllTests
{
    private static readonly string[] RequiredExports = ["EmbeddedUIHandler", "InitializeEmbeddedUI", "ShutdownEmbeddedUI"];

    [NativeDllFact("x86")]
    public void X86DllIs32BitAndExportsTheContract() => Verify("x86", 0x014C, 0x10B);

    [NativeDllFact("x64")]
    public void X64DllIs64BitAndExportsTheContract() => Verify("x64", 0x8664, 0x20B);

    [NativeDllFact("x64")]
    public void RowsCanBeBuiltFromTheRealDll()
    {
        var rows = EmbeddedUiRows.Create(NativeDll.Find("x64")!, []);
        Assert.Single(rows);
    }

    private static void Verify(string arch, ushort machine, ushort magic)
    {
        var pe = PeFile.Read(NativeDll.Find(arch)!);
        Assert.Equal(machine, pe.Machine);
        Assert.Equal(magic, pe.Magic);
        Assert.Equal(RequiredExports, pe.Exports.Order(StringComparer.Ordinal));
    }

    /// <summary>Minimal PE reader: machine type and export names.</summary>
    private sealed record PeFile(ushort Machine, ushort Magic, IReadOnlyList<string> Exports)
    {
        public static PeFile Read(string path)
        {
            var b = File.ReadAllBytes(path);
            var pe = BitConverter.ToInt32(b, 0x3C);
            Assert.Equal(0x00004550u, BitConverter.ToUInt32(b, pe)); // "PE\0\0"
            var machine = BitConverter.ToUInt16(b, pe + 4);
            var sections = BitConverter.ToUInt16(b, pe + 6);
            var optionalSize = BitConverter.ToUInt16(b, pe + 20);
            var opt = pe + 24;
            var magic = BitConverter.ToUInt16(b, opt);
            var dataDirectory = opt + (magic == 0x20B ? 112 : 96);
            var exportRva = BitConverter.ToUInt32(b, dataDirectory);
            var sectionTable = opt + optionalSize;

            int ToOffset(uint rva)
            {
                for (var i = 0; i < sections; i++)
                {
                    var s = sectionTable + (i * 40);
                    var virtualAddress = BitConverter.ToUInt32(b, s + 12);
                    var rawSize = BitConverter.ToUInt32(b, s + 16);
                    var rawPointer = BitConverter.ToUInt32(b, s + 20);
                    if (rva >= virtualAddress && rva < virtualAddress + Math.Max(rawSize, BitConverter.ToUInt32(b, s + 8)))
                    {
                        return (int)(rva - virtualAddress + rawPointer);
                    }
                }

                throw new InvalidDataException("RVA outside every section.");
            }

            var names = new List<string>();
            if (exportRva != 0)
            {
                var dir = ToOffset(exportRva);
                var count = BitConverter.ToUInt32(b, dir + 24);
                var namesOffset = ToOffset(BitConverter.ToUInt32(b, dir + 32));
                for (var i = 0; i < count; i++)
                {
                    var at = ToOffset(BitConverter.ToUInt32(b, namesOffset + (i * 4)));
                    var end = Array.IndexOf(b, (byte)0, at);
                    names.Add(System.Text.Encoding.ASCII.GetString(b, at, end - at));
                }
            }

            return new PeFile(machine, magic, names);
        }
    }
}
