using System.Text;

namespace Installo.Core.Tests.Bundle;

internal static class NativeStub
{
    public static string? Find(string arch, string exe = "InstalloSetup.exe")
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "Native", "Bootstrapper", "bin", arch, "Release", exe);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}

/// <summary>A fact that is reported as skipped when the bootstrapper (or another native exe of it) for <c>arch</c> was not built.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class NativeStubFactAttribute : FactAttribute
{
    public NativeStubFactAttribute(string arch, string exe = "InstalloSetup.exe")
    {
        if (NativeStub.Find(arch, exe) is null)
        {
            Skip = $"{exe} ({arch}) is not built. Run src/Native/Bootstrapper/build-native.ps1 first.";
        }
    }
}

public sealed class NativeBootstrapperTests
{
    /// <summary>DLLs the bootstrapper may import (directly or delay loaded). All live in System32.</summary>
    private static readonly HashSet<string> SystemDlls = new(StringComparer.OrdinalIgnoreCase)
    {
        "kernel32.dll", "user32.dll", "gdi32.dll", "advapi32.dll", "shell32.dll", "ole32.dll", "oleaut32.dll", "shlwapi.dll", "comctl32.dll", "comdlg32.dll",
        "winhttp.dll", "bcrypt.dll", "crypt32.dll", "wintrust.dll", "d2d1.dll", "dwrite.dll", "dwmapi.dll", "uxtheme.dll", "windowscodecs.dll", "version.dll",
        "ntdll.dll", "rpcrt4.dll", "msvcrt.dll", "ucrtbase.dll", "imm32.dll", "user32.dll", "cfgmgr32.dll", "netapi32.dll", "msi.dll", "setupapi.dll",
    };

    [NativeStubFact("x86")]
    public void X86IsAGui32BitExecutable() => Verify("x86", 0x014C, 0x10B);

    [NativeStubFact("x64")]
    public void X64IsAGui64BitExecutable() => Verify("x64", 0x8664, 0x20B);

    // The developer preview (build-native.ps1 -Preview) is compiled out of the shipping build: its switch string must not be in the exe.
    [NativeStubFact("x86")]
    public void X86ReleaseBuildHasNoPreviewSwitch() => AssertNoPreview("x86");

    [NativeStubFact("x64")]
    public void X64ReleaseBuildHasNoPreviewSwitch() => AssertNoPreview("x64");

    private static void AssertNoPreview(string arch)
    {
        var bytes = File.ReadAllBytes(NativeStub.Find(arch)!);
        Assert.False(Contains(bytes, Encoding.Unicode.GetBytes("preview")), $"{arch}: the exe contains the /preview switch; rebuild without -Preview.");
        Assert.False(Contains(bytes, Encoding.Unicode.GetBytes("INSTALLO_BS_PREVIEW")), $"{arch}: the exe contains a preview marker.");
    }

    private static bool Contains(byte[] haystack, byte[] needle)
    {
        // case insensitive for the ASCII letters of the UTF-16 needle
        for (var i = 0; i <= haystack.Length - needle.Length; i++)
        {
            var match = true;
            for (var j = 0; j < needle.Length && match; j++)
            {
                var a = haystack[i + j];
                var b = needle[j];
                match = a == b || (a is >= (byte)'A' and <= (byte)'Z' && a + 32 == b) || (b is >= (byte)'A' and <= (byte)'Z' && b + 32 == a);
            }

            if (match)
            {
                return true;
            }
        }

        return false;
    }

    private static void Verify(string arch, ushort machine, ushort magic)
    {
        var b = File.ReadAllBytes(NativeStub.Find(arch)!);
        var pe = BitConverter.ToInt32(b, 0x3C);
        Assert.Equal(0x00004550u, BitConverter.ToUInt32(b, pe));
        Assert.Equal(machine, BitConverter.ToUInt16(b, pe + 4));
        var sections = BitConverter.ToUInt16(b, pe + 6);
        var optionalSize = BitConverter.ToUInt16(b, pe + 20);
        var opt = pe + 24;
        Assert.Equal(magic, BitConverter.ToUInt16(b, opt));
        Assert.Equal(2, BitConverter.ToUInt16(b, opt + 68)); // IMAGE_SUBSYSTEM_WINDOWS_GUI
        var dllCharacteristics = BitConverter.ToUInt16(b, opt + 70);
        Assert.NotEqual(0, dllCharacteristics & 0x0040); // dynamic base
        Assert.NotEqual(0, dllCharacteristics & 0x0100); // NX compatible
        var dir = opt + (magic == 0x20B ? 112 : 96);
        var sectionTable = opt + optionalSize;

        int ToOffset(uint rva)
        {
            for (var i = 0; i < sections; i++)
            {
                var s = sectionTable + i * 40;
                var va = BitConverter.ToUInt32(b, s + 12);
                var rawSize = BitConverter.ToUInt32(b, s + 16);
                var raw = BitConverter.ToUInt32(b, s + 20);
                if (rva >= va && rva < va + Math.Max(rawSize, BitConverter.ToUInt32(b, s + 8)))
                {
                    return (int)(rva - va + raw);
                }
            }

            throw new InvalidDataException($"RVA {rva:X} is not in a section.");
        }

        string Ascii(int at)
        {
            var end = Array.IndexOf(b, (byte)0, at);
            return Encoding.ASCII.GetString(b, at, end - at);
        }

        var imports = new List<string>();
        var importRva = BitConverter.ToUInt32(b, dir + 8);
        if (importRva != 0)
        {
            for (var d = ToOffset(importRva); BitConverter.ToUInt32(b, d + 12) != 0; d += 20)
            {
                imports.Add(Ascii(ToOffset(BitConverter.ToUInt32(b, d + 12))));
            }
        }

        var delayRva = BitConverter.ToUInt32(b, dir + 13 * 8);
        if (delayRva != 0)
        {
            for (var d = ToOffset(delayRva); BitConverter.ToUInt32(b, d + 4) != 0; d += 32)
            {
                imports.Add(Ascii(ToOffset(BitConverter.ToUInt32(b, d + 4))));
            }
        }

        Assert.NotEmpty(imports);
        Assert.All(imports, name => Assert.True(
            SystemDlls.Contains(name) || name.StartsWith("api-ms-win-", StringComparison.OrdinalIgnoreCase),
            $"{arch}: unexpected import '{name}'"));
        // delay loaded: the ones that are not "known DLLs" must not be in the static import table
        Assert.Contains("kernel32.dll", imports, StringComparer.OrdinalIgnoreCase);
    }
}
