using System.Text;
using Installo.Studio.Documents;

namespace Installo.Studio.Tests;

public class FileFormatTests
{
    [Fact]
    public void Decode_DetectsBomAndLineEndings()
    {
        (string text, FileFormat f) = FileFormat.Decode([0xEF, 0xBB, 0xBF, .. "a\r\nb\r\n"u8.ToArray()]);
        Assert.Equal("a\nb\n", text);
        Assert.True(f.HasBom);
        Assert.Equal("\r\n", f.LineEnding);
    }

    [Fact]
    public void Decode_LfAndNoBom()
    {
        (string text, FileFormat f) = FileFormat.Decode("a\nb\n"u8.ToArray());
        Assert.Equal("a\nb\n", text);
        Assert.False(f.HasBom);
        Assert.Equal("\n", f.LineEnding);
    }

    [Fact]
    public void Decode_MixedUsesTheDominantEnding()
    {
        Assert.Equal("\r\n", FileFormat.DetectLineEnding("a\r\nb\r\nc\n"));
        Assert.Equal("\n", FileFormat.DetectLineEnding("a\nb\nc\r\n"));
    }

    [Fact]
    public void Decode_InvalidUtf8FallsBackToLatin1AndRoundTrips()
    {
        byte[] bytes = [0x61, 0xE9, 0x62];
        (string text, FileFormat f) = FileFormat.Decode(bytes);
        Assert.Equal("a\u00E9b", text);
        Assert.Equal(bytes, f.Encode(text));
    }

    [Fact]
    public void Decode_HebrewUtf8RoundTrips()
    {
        byte[] bytes = new UTF8Encoding(false).GetBytes("name: \u05E9\u05DC\u05D5\u05DD\r\n");
        (string text, FileFormat f) = FileFormat.Decode(bytes);
        Assert.Equal(bytes, f.Encode(text));
    }

    [Fact]
    public void NormalizeToLf_HandlesLoneCr()
    {
        Assert.Equal("a\nb\nc", FileFormat.NormalizeToLf("a\r\nb\rc"));
    }
}
