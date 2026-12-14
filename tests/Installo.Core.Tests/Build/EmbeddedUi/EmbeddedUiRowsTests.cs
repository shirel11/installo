using Installo.Core.Build.EmbeddedUi;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Tests.Build.EmbeddedUi;

public sealed class EmbeddedUiRowsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-eui-rows-" + Guid.NewGuid().ToString("N"));

    public EmbeddedUiRowsTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private string Make(string name)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, "x");
        return path;
    }

    [Fact]
    public void DllRowHasUiAndBasicAttributesAndAllMessages()
    {
        var rows = EmbeddedUiRows.Create(Make("a.dll"), []);

        var row = Assert.Single(rows);
        Assert.Equal("MsiEmbeddedUI", row.Table);
        Assert.Equal(MsiTables.MsiEmbeddedUI.Columns.Count, row.Values.Length);
        Assert.Equal(EmbeddedUiRows.DllRowId, row.Values[0]);
        Assert.Equal("InstalloEmbeddedUi.dll", row.Values[1]);
        Assert.Equal(3, row.Values[2]);
        Assert.Equal(EmbeddedUiRows.MessageFilter, row.Values[3]);
        var data = Assert.IsType<FileInfo>(row.Values[4]);
        Assert.EndsWith("a.dll", data.Name);
    }

    [Theory]
    [InlineData(EmbeddedUiMessages.FatalExit, 1 << 0)]
    [InlineData(EmbeddedUiMessages.Error, 1 << 1)]
    [InlineData(EmbeddedUiMessages.Warning, 1 << 2)]
    [InlineData(EmbeddedUiMessages.User, 1 << 3)]
    [InlineData(EmbeddedUiMessages.Info, 1 << 4)]
    [InlineData(EmbeddedUiMessages.FilesInUse, 1 << 5)]
    [InlineData(EmbeddedUiMessages.ResolveSource, 1 << 6)]
    [InlineData(EmbeddedUiMessages.OutOfDiskSpace, 1 << 7)]
    [InlineData(EmbeddedUiMessages.ActionStart, 1 << 8)]
    [InlineData(EmbeddedUiMessages.ActionData, 1 << 9)]
    [InlineData(EmbeddedUiMessages.Progress, 1 << 10)]
    [InlineData(EmbeddedUiMessages.CommonData, 1 << 11)]
    [InlineData(EmbeddedUiMessages.Initialize, 1 << 12)]
    [InlineData(EmbeddedUiMessages.Terminate, 1 << 13)]
    [InlineData(EmbeddedUiMessages.ShowDialog, 1 << 14)]
    [InlineData(EmbeddedUiMessages.RmFilesInUse, 0x2000000)]
    [InlineData(EmbeddedUiMessages.InstallStart, 0x4000000)]
    [InlineData(EmbeddedUiMessages.InstallEnd, 0x8000000)]
    public void MessageFilterContainsEachDocumentedBit(EmbeddedUiMessages message, int documentedValue)
    {
        Assert.Equal(documentedValue, (int)message);
        Assert.Equal(documentedValue, EmbeddedUiRows.MessageFilter & documentedValue);
    }

    [Fact]
    public void MessageFilterHasNoUndocumentedBits()
    {
        Assert.Equal(0x0E007FFF, EmbeddedUiRows.MessageFilter);
    }

    [Fact]
    public void ResourcesFollowTheDllAsPlainRows()
    {
        var rows = EmbeddedUiRows.Create(Make("a.dll"),
        [
            ("logo.png", Make("l.png")),
            ("license.rtf", Make("l.rtf")),
            ("strings.txt", Make("s.txt")),
        ]);

        Assert.Equal(4, rows.Count);
        foreach (var r in rows.Skip(1))
        {
            Assert.Equal(0, r.Values[2]);
            Assert.Null(r.Values[3]);
            Assert.IsType<FileInfo>(r.Values[4]);
        }

        Assert.Equal(["logo.png", "license.rtf", "strings.txt"], rows.Skip(1).Select(r => (string)r.Values[1]!));
        Assert.Equal(rows.Count, rows.Select(r => (string)r.Values[0]!).Distinct().Count());
        Assert.All(rows, r => Assert.True(((string)r.Values[0]!).Length <= 72));
    }

    [Fact]
    public void RejectsBadResourceNames()
    {
        var dll = Make("a.dll");
        var file = Make("f.bin");
        Assert.Throws<ArgumentException>(() => EmbeddedUiRows.Create(dll, [("noextension", file)]));
        Assert.Throws<ArgumentException>(() => EmbeddedUiRows.Create(dll, [(@"dir\x.png", file)]));
        Assert.Throws<ArgumentException>(() => EmbeddedUiRows.Create(dll, [("x.png", file), ("X.PNG", file)]));
        Assert.Throws<ArgumentException>(() => EmbeddedUiRows.Create(dll, [("InstalloEmbeddedUi.dll", file)]));
    }

    [Fact]
    public void MissingFilesAreReported()
    {
        Assert.Throws<FileNotFoundException>(() => EmbeddedUiRows.Create(Path.Combine(_dir, "none.dll"), []));
        Assert.Throws<FileNotFoundException>(() => EmbeddedUiRows.Create(Make("a.dll"), [("x.png", Path.Combine(_dir, "none.png"))]));
    }
}
