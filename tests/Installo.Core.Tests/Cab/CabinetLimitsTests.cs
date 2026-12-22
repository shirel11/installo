using Installo.Core.Cab;

namespace Installo.Core.Tests.Cab;

/// <summary>Name rules, size limit, failure cleanup and reading of damaged cabinets.</summary>
public sealed class CabinetLimitsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "installo-cablimits-" + Guid.NewGuid().ToString("N"));

    public CabinetLimitsTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    private string Source(string name = "a.bin", int size = 3)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, new byte[size]);
        return path;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(72)] // the longest MSI key
    [InlineData(200)]
    public void NameUpToTheLimitRoundTrips(int length)
    {
        var name = new string('n', length);
        var builder = new CabinetBuilder();
        builder.Add(Source(), name);
        var cab = Path.Combine(_root, "n.cab");

        builder.Build(cab);

        var output = Path.Combine(_root, "out");
        Assert.Equal([name], CabinetExtractor.Extract(cab, output));
        Assert.Equal(3, new FileInfo(Path.Combine(output, name)).Length);
    }

    [Fact]
    public void NameOf255IsAcceptedAndOf256IsNot()
    {
        var builder = new CabinetBuilder();
        builder.Add(Source(), new string('a', 255));

        var ex = Assert.Throws<ArgumentException>(() => builder.Add(Source(), new string('b', 256)));

        Assert.Contains("255", ex.Message);
        Assert.Equal(1, builder.Count);
    }

    [Theory]
    [InlineData("tab\there")]
    [InlineData("line\nbreak")]
    [InlineData("nul\0x")]
    [InlineData("del\u007F")]
    [InlineData("\u05E9\u05DD")]
    public void ControlAndNonAsciiNamesAreRejected(string name) =>
        Assert.Throws<ArgumentException>(() => new CabinetBuilder().Add(Source(), name));

    [Fact]
    public void SpacesAndPunctuationAreAllowed()
    {
        var builder = new CabinetBuilder();
        builder.Add(Source(), "a b (1)~!.dll");

        Assert.Equal(1, builder.Count);
    }

    [Fact]
    public void SameSourceUnderTwoNamesIsStoredTwice()
    {
        var builder = new CabinetBuilder();
        var source = Source();
        builder.Add(source, "one");
        builder.Add(source, "two");
        var cab = Path.Combine(_root, "d.cab");

        builder.Build(cab);

        Assert.Equal(["one", "two"], CabinetExtractor.Extract(cab, Path.Combine(_root, "out")));
    }

    [Fact]
    public void AMissingSourceDoesNotReserveTheName()
    {
        var builder = new CabinetBuilder();
        Assert.Throws<FileNotFoundException>(() => builder.Add(Path.Combine(_root, "nope"), "x"));

        builder.Add(Source(), "x");

        Assert.Equal(1, builder.Count);
    }

    [Fact]
    public void EmptyCabinetIsRefusedAndNothingIsWritten()
    {
        var cab = Path.Combine(_root, "empty.cab");

        Assert.Throws<InvalidOperationException>(() => new CabinetBuilder().Build(cab));

        Assert.False(File.Exists(cab));
    }

    [Fact]
    public void InputAboveTwoGigabytesIsRefusedBeforeAnythingIsCompressed()
    {
        // 2048 entries of the same 1 MiB file add up to 2 GiB without using 2 GiB of disk.
        var builder = new CabinetBuilder();
        var source = Source("mb.bin", 1 << 20);
        for (var i = 0; i < 2048; i++)
        {
            builder.Add(source, "f" + i);
        }

        var cab = Path.Combine(_root, "big.cab");

        var ex = Assert.Throws<CabinetException>(() => builder.Build(cab));

        Assert.Contains("2 GB", ex.Message);
        Assert.False(File.Exists(cab));
    }

    [Fact]
    public void ExtractingSomethingThatIsNotACabinetThrowsCabinetException()
    {
        var path = Path.Combine(_root, "bad.cab");
        File.WriteAllText(path, "this is not a cabinet");

        var ex = Assert.Throws<CabinetException>(() => CabinetExtractor.Extract(path, Path.Combine(_root, "out")));

        Assert.Contains("FDI", ex.Message);
    }

    [Fact]
    public void ExtractingATruncatedCabinetThrowsCabinetException()
    {
        var builder = new CabinetBuilder();
        var data = new byte[100_000];
        new Random(7).NextBytes(data);
        var source = Path.Combine(_root, "r.bin");
        File.WriteAllBytes(source, data);
        builder.Add(source, "r.bin");
        var cab = Path.Combine(_root, "t.cab");
        builder.Build(cab);
        File.WriteAllBytes(cab, File.ReadAllBytes(cab)[..20_000]);

        Assert.Throws<CabinetException>(() => CabinetExtractor.Extract(cab, Path.Combine(_root, "out")));
    }

    [Fact]
    public void ExtractingAMissingCabinetThrowsFileNotFound() =>
        Assert.Throws<FileNotFoundException>(() => CabinetExtractor.Extract(Path.Combine(_root, "nope.cab"), _root));
}
