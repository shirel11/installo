using System.Text.Json;
using System.Text.Json.Nodes;
using Installo.Studio.Protocol;
using Installo.Studio.Theming;

namespace Installo.Studio.Tests;

public class HostMessagesTests
{
    private static readonly ThemeMessage Theme = ThemeMapper.Build(ThemeKind.Dark, "#0078D4");

    [Fact]
    public void Init_HasAllProtocolFields()
    {
        JsonNode n = JsonNode.Parse(HostMessages.Init("a: 1\n", 1, "file:///c:/x/installo.yaml", Theme, "he", true))!;
        Assert.Equal("init", (string?)n["type"]);
        Assert.Equal("a: 1\n", (string?)n["text"]);
        Assert.Equal(1, (int?)n["version"]);
        Assert.Equal("file:///c:/x/installo.yaml", (string?)n["uri"]);
        Assert.Equal("he", (string?)n["locale"]);
        Assert.True((bool?)n["readOnly"]);
        Assert.Equal("dark", (string?)n["theme"]!["kind"]);
        Assert.Equal(24, n["theme"]!["vars"]!.AsObject().Count);
    }

    [Fact]
    public void TextChanged_AndTheme()
    {
        JsonNode t = JsonNode.Parse(HostMessages.TextChanged("x", 4))!;
        Assert.Equal("textChanged", (string?)t["type"]);
        Assert.Equal(4, (int?)t["version"]);
        Assert.Equal("theme", (string?)JsonNode.Parse(HostMessages.Theme(Theme))!["type"]);
    }

    [Fact]
    public void RpcResult_EchoesNumberAndStringIds()
    {
        using JsonDocument num = JsonDocument.Parse("7");
        using JsonDocument str = JsonDocument.Parse("\"a-1\"");
        JsonNode a = JsonNode.Parse(HostMessages.RpcResult(num.RootElement, new JsonArray("x")))!;
        Assert.Equal(7, (int?)a["id"]);
        Assert.Equal("x", (string?)a["result"]![0]);
        JsonNode b = JsonNode.Parse(HostMessages.RpcResult(str.RootElement, null))!;
        Assert.Equal("a-1", (string?)b["id"]);
    }

    [Fact]
    public void RpcError_HasCodeAndMessage()
    {
        using JsonDocument id = JsonDocument.Parse("1");
        JsonNode n = JsonNode.Parse(HostMessages.RpcError(id.RootElement, HostMessages.MethodNotFound, "nope"))!;
        Assert.Equal(-32601, (int?)n["error"]!["code"]);
        Assert.Equal("nope", (string?)n["error"]!["message"]);
        Assert.Null(n["result"]);
    }

    [Fact]
    public void Notification_CarriesMethodAndParams()
    {
        using JsonDocument p = JsonDocument.Parse("""{"step":1,"total":8}""");
        JsonNode n = JsonNode.Parse(HostMessages.Notification("installo/progress", p.RootElement))!;
        Assert.Equal("notification", (string?)n["type"]);
        Assert.Equal("installo/progress", (string?)n["method"]);
        Assert.Equal(8, (int?)n["params"]!["total"]);
    }
}
