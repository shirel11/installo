using System.Diagnostics;
using Installo.Core.Cab;

namespace Installo.Core.Tests.Cab;

public sealed class CabinetBuilderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "installo-cabtests-" + Guid.NewGuid().ToString("N"));

    public CabinetBuilderTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    private string Write(string relative, byte[] content)
    {
        string path = Path.Combine(_root, "src", relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }

    private static byte[] Random(int size, int seed)
    {
        var data = new byte[size];
        new System.Random(seed).NextBytes(data);
        return data;
    }

    private Dictionary<string, byte[]> CreateSources(CabinetBuilder builder)
    {
        var expected = new Dictionary<string, byte[]>
        {
            ["hello.txt"] = "hello world, hello world, hello world"u8.ToArray(),
            ["empty.bin"] = [],
            ["Nested_File.dat"] = Random(70_000, 1),
            ["big.bin"] = Random(5 * 1024 * 1024, 2),
        };
        builder.Add(Write("hello.txt", expected["hello.txt"]), "hello.txt");
        builder.Add(Write("empty.bin", expected["empty.bin"]), "empty.bin");
        builder.Add(Write(Path.Combine("a", "b", "c", "x.dat"), expected["Nested_File.dat"]), "Nested_File.dat");
        builder.Add(Write("big.bin", expected["big.bin"]), "big.bin");
        return expected;
    }

    private string Extract(string cab)
    {
        string outDir = Path.Combine(_root, "out-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outDir);
        var psi = new ProcessStartInfo("expand.exe")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add(cab);
        psi.ArgumentList.Add("-F:*");
        psi.ArgumentList.Add(outDir);
        using var p = Process.Start(psi)!;
        string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, "expand.exe failed: " + output);
        return outDir;
    }

    [Theory]
    [InlineData(CabCompression.None)]
    [InlineData(CabCompression.Mszip)]
    [InlineData(CabCompression.Lzx21)]
    public void Build_RoundTripsThroughExpand(CabCompression compression)
    {
        var builder = new CabinetBuilder();
        var expected = CreateSources(builder);
        string cab = Path.Combine(_root, "t.cab");

        builder.Build(cab, compression);

        string outDir = Extract(cab);
        var actualNames = Directory.GetFiles(outDir).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal).ToArray(), actualNames);
        foreach (var (name, bytes) in expected)
            Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(outDir, name)));
    }

    [Theory]
    [InlineData(CabCompression.None)]
    [InlineData(CabCompression.Mszip)]
    [InlineData(CabCompression.Lzx21)]
    public void Build_IsByteIdenticalAcrossRuns(CabCompression compression)
    {
        var first = new CabinetBuilder();
        CreateSources(first);
        string cab1 = Path.Combine(_root, "one.cab");
        first.Build(cab1, compression);

        Thread.Sleep(2100); // would change DOS timestamps if they leaked into the output
        foreach (var f in Directory.GetFiles(Path.Combine(_root, "src"), "*", SearchOption.AllDirectories))
            File.SetLastWriteTimeUtc(f, DateTime.UtcNow);

        var second = new CabinetBuilder();
        CreateSources(second);
        string cab2 = Path.Combine(_root, "two.cab");
        second.Build(cab2, compression);

        Assert.Equal(File.ReadAllBytes(cab1), File.ReadAllBytes(cab2));
    }

    [Fact]
    public void Compression_ReducesSizeOfCompressibleData()
    {
        string src = Write("zeros.bin", new byte[1_000_000]);
        long Size(CabCompression c)
        {
            var b = new CabinetBuilder();
            b.Add(src, "zeros.bin");
            string cab = Path.Combine(_root, $"z-{c}.cab");
            b.Build(cab, c);
            return new FileInfo(cab).Length;
        }
        long none = Size(CabCompression.None), zip = Size(CabCompression.Mszip), lzx = Size(CabCompression.Lzx21);
        Assert.True(zip < none / 10);
        Assert.True(lzx < none / 10);
    }

    [Fact]
    public void Add_MissingSource_ThrowsFileNotFound()
    {
        var builder = new CabinetBuilder();
        var ex = Assert.Throws<FileNotFoundException>(() => builder.Add(Path.Combine(_root, "nope.txt"), "nope.txt"));
        Assert.Contains("nope.txt", ex.Message);
    }

    [Fact]
    public void Build_SourceDeletedAfterAdd_ThrowsFileNotFound()
    {
        string src = Write("gone.txt", [1, 2, 3]);
        var builder = new CabinetBuilder();
        builder.Add(src, "gone.txt");
        File.Delete(src);
        Assert.Throws<FileNotFoundException>(() => builder.Build(Path.Combine(_root, "g.cab")));
    }

    [Fact]
    public void Add_RejectsBadNames()
    {
        string src = Write("a.txt", [1]);
        var builder = new CabinetBuilder();
        builder.Add(src, "a.txt");
        Assert.Throws<ArgumentException>(() => builder.Add(src, "A.TXT"));
        Assert.Throws<ArgumentException>(() => builder.Add(src, "caf\u00e9.txt"));
        Assert.Throws<ArgumentException>(() => builder.Add(src, ""));
    }

    [Fact]
    public void Build_WithoutFiles_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => new CabinetBuilder().Build(Path.Combine(_root, "e.cab")));
    }

    [Fact]
    public void Build_CancelledDuringCompression_ThrowsAndLeavesNoFile()
    {
        var builder = new CabinetBuilder();
        builder.Add(Write("huge.bin", Random(64 * 1024 * 1024, 3)), "huge.bin");
        string cab = Path.Combine(_root, "cancel.cab");
        using var cancel = new CancellationTokenSource();
        cancel.CancelAfter(TimeSpan.FromMilliseconds(100)); // LZX needs seconds for this much data

        Assert.ThrowsAny<OperationCanceledException>(() => builder.Build(cab, CabCompression.Lzx21, cancel.Token));
        Assert.False(File.Exists(cab));
    }

    [Fact]
    public void Build_OverwritesExistingCabinet()
    {
        // Two files: expand.exe treats a single-file cabinet specially (names the output after the cab).
        string cab = Path.Combine(_root, "o.cab");
        File.WriteAllText(cab, "old");
        var builder = new CabinetBuilder();
        builder.Add(Write("a.txt", [1, 2, 3]), "a.txt");
        builder.Add(Write("b.txt", [4, 5]), "b.txt");
        builder.Build(cab);
        string outDir = Extract(cab);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(outDir, "a.txt")));
        Assert.Equal([4, 5], File.ReadAllBytes(Path.Combine(outDir, "b.txt")));
    }
}
