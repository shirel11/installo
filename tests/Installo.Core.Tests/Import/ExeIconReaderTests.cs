using Installo.Core.Import;

namespace Installo.Core.Tests.Import;

public sealed class ExeIconReaderTests
{
    [Fact]
    public void Reads_the_first_icon_group_of_a_dll_as_an_ico_file()
    {
        var ico = ExeIconReader.ReadIco(Path.Combine(Environment.SystemDirectory, "shell32.dll"));
        Assert.NotNull(ico);
        Assert.Equal([0, 0, 1, 0], ico![..4]);
        int count = BitConverter.ToUInt16(ico, 4);
        Assert.True(count > 0);
        // The last image ends exactly at the end of the file.
        var lastEntry = 6 + ((count - 1) * 16);
        Assert.Equal(ico.Length, BitConverter.ToInt32(ico, lastEntry + 12) + BitConverter.ToInt32(ico, lastEntry + 8));
    }

    [Fact]
    public void Returns_null_for_a_file_without_icons()
    {
        var file = Path.Combine(Path.GetTempPath(), "installo-noicon-" + Guid.NewGuid().ToString("N") + ".exe");
        File.WriteAllText(file, "not a program");
        try
        {
            Assert.Null(ExeIconReader.ReadIco(file));
        }
        finally
        {
            File.Delete(file);
        }
    }
}
