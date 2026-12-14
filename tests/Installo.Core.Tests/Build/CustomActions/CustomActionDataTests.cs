using Installo.Core.Build.CustomActions;

namespace Installo.Core.Tests.Build.CustomActions;

public class CustomActionDataTests
{
    private static Dictionary<string, string> Rec(params (string Key, string Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => p.Value);

    [Fact]
    public void RoundTripsSimpleRecords()
    {
        var records = new[] { Rec(("Op", "install"), ("Name", "My rule")), Rec(("Op", "remove"), ("Name", "Other")) };

        var decoded = CustomActionData.Decode(CustomActionData.Encode(records));

        Assert.Equal(2, decoded.Count);
        Assert.Equal(records[0], decoded[0]);
        Assert.Equal(records[1], decoded[1]);
    }

    [Theory]
    [InlineData("a=b=c")]
    [InlineData("line1\r\nline2\nline3")]
    [InlineData("quote \" backslash \\ pipe | semicolon ; comma ,")]
    [InlineData("[INSTALLDIR]app.exe and [\\[]brackets[\\]]")]
    [InlineData("שלום עולם \u00e9\u4e2d\ud83d\ude00")]
    [InlineData("<Task><Command>C:\\Program Files\\App\\a.exe</Command></Task>")]
    [InlineData("   leading and trailing   ")]
    [InlineData("\t")]
    [InlineData("")]
    [InlineData("=")]
    [InlineData("\u0000nul\u0001ctrl\u001dgs\u001bsep")]
    public void RoundTripsTrickyValues(string value)
    {
        var records = new[] { Rec(("First", "x"), ("Value", value), ("Last", value)), Rec(("Value", value)) };

        var decoded = CustomActionData.Decode(CustomActionData.Encode(records));

        Assert.Equal(2, decoded.Count);
        Assert.Equal(value, decoded[0]["Value"]);
        Assert.Equal(value, decoded[0]["Last"]);
        Assert.Equal("x", decoded[0]["First"]);
        Assert.Equal(value, decoded[1]["Value"]);
    }

    [Fact]
    public void EncodesWithDocumentedSeparators()
    {
        var data = CustomActionData.Encode([Rec(("A", "1"), ("B", "2")), Rec(("C", "3"))]);

        Assert.Equal("A=1\u001FB=2\u001EC=3", data);
    }

    [Fact]
    public void EmptyInputGivesEmptyData()
    {
        Assert.Equal(string.Empty, CustomActionData.Encode([]));
        Assert.Empty(CustomActionData.Decode(string.Empty));
    }

    [Theory]
    [InlineData("a\u001Fb")]
    [InlineData("a\u001Eb")]
    public void RejectsReservedCharactersInValues(string value)
    {
        Assert.Throws<ArgumentException>(() => CustomActionData.Encode([Rec(("K", value))]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a=b")]
    [InlineData("a\u001Fb")]
    public void RejectsBadKeys(string key)
    {
        Assert.Throws<ArgumentException>(() => CustomActionData.Encode([Rec((key, "v"))]));
    }

    [Fact]
    public void RejectsEmptyRecord()
    {
        Assert.Throws<ArgumentException>(() => CustomActionData.Encode([new Dictionary<string, string>()]));
    }
}
