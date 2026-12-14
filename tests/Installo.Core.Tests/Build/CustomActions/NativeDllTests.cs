using System.Text;
using System.Text.RegularExpressions;
using Installo.Core.Build.CustomActions;

namespace Installo.Core.Tests.Build.CustomActions;

/// <summary>Skips a test with a clear message when the native DLL for a platform has not been built.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class NativeFactAttribute : FactAttribute
{
    public NativeFactAttribute(string platform)
    {
        if (NativeCustomActions.FindDll(platform) is null)
        {
            Skip = $"The native custom action DLL for {platform} is not built. Run src\\Native\\CustomActions\\build-native.ps1 to enable this test.";
        }
    }
}

/// <summary>Tests of the built native DLL (read from disk only; nothing is loaded or executed).</summary>
public class NativeDllTests
{
    [NativeFact("x86")]
    public void X86DllExportsTheExpectedFunctions() => AssertDll("x86", 0x014C);

    [NativeFact("x64")]
    public void X64DllExportsTheExpectedFunctions() => AssertDll("x64", 0x8664);

    [NativeFact("arm64")]
    public void Arm64DllExportsTheExpectedFunctions() => AssertDll("arm64", 0xAA64);

    private static void AssertDll(string platform, int machine)
    {
        var dll = NativeCustomActions.FindDll(platform)!;
        var bytes = File.ReadAllBytes(dll.FullName);

        var pe = PeFile.Read(bytes);

        Assert.Equal(machine, pe.Machine);
        Assert.Equal(NativeCustomActions.ExportedFunctionNames.Order(StringComparer.Ordinal), pe.ExportNames.Order(StringComparer.Ordinal));

        // Static CRT: the DLL must not need the VC++ redistributable.
        var text = Encoding.ASCII.GetString(bytes);
        Assert.DoesNotMatch(new Regex("vcruntime|msvcp|ucrtbase|api-ms-win-crt", RegexOptions.IgnoreCase), text);
    }

    [Fact]
    public void FindDllRejectsUnknownPlatforms() => Assert.Throws<ArgumentException>(() => NativeCustomActions.FindDll("sparc"));

    [Fact]
    public void PeReaderParsesExportsOfAKnownSystemDll()
    {
        var kernel32 = Path.Combine(Environment.SystemDirectory, "kernel32.dll");

        var pe = PeFile.Read(File.ReadAllBytes(kernel32));

        Assert.Contains("CreateFileW", pe.ExportNames);
    }
}

/// <summary>Minimal PE reader: machine type and export names.</summary>
internal sealed record PeFile(int Machine, IReadOnlyList<string> ExportNames)
{
    public static PeFile Read(byte[] data)
    {
        var peOffset = BitConverter.ToInt32(data, 0x3C);
        Assert.Equal(0x00004550u, BitConverter.ToUInt32(data, peOffset)); // "PE\0\0"
        var machine = BitConverter.ToUInt16(data, peOffset + 4);
        var sectionCount = BitConverter.ToUInt16(data, peOffset + 6);
        var optionalSize = BitConverter.ToUInt16(data, peOffset + 20);
        var optional = peOffset + 24;
        var magic = BitConverter.ToUInt16(data, optional);
        var dataDirectory = optional + (magic == 0x20B ? 112 : 96);
        var exportRva = BitConverter.ToUInt32(data, dataDirectory);
        var sections = optional + optionalSize;

        int ToOffset(uint rva)
        {
            for (var i = 0; i < sectionCount; i++)
            {
                var s = sections + (i * 40);
                var virtualSize = BitConverter.ToUInt32(data, s + 8);
                var virtualAddress = BitConverter.ToUInt32(data, s + 12);
                var rawSize = BitConverter.ToUInt32(data, s + 16);
                var rawPointer = BitConverter.ToUInt32(data, s + 20);
                if (rva >= virtualAddress && rva < virtualAddress + Math.Max(virtualSize, rawSize))
                {
                    return (int)(rawPointer + (rva - virtualAddress));
                }
            }

            throw new InvalidDataException($"RVA 0x{rva:X} is not inside a section.");
        }

        var names = new List<string>();
        if (exportRva != 0)
        {
            var directory = ToOffset(exportRva);
            var nameCount = BitConverter.ToUInt32(data, directory + 24);
            var namesTable = ToOffset(BitConverter.ToUInt32(data, directory + 32));
            for (var i = 0; i < nameCount; i++)
            {
                var start = ToOffset(BitConverter.ToUInt32(data, namesTable + (i * 4)));
                var end = Array.IndexOf(data, (byte)0, start);
                names.Add(Encoding.ASCII.GetString(data, start, end - start));
            }
        }

        return new PeFile(machine, names);
    }
}
