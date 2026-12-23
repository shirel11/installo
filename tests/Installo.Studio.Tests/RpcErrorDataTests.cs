using System.Text.Json;
using System.Text.Json.Nodes;
using Installo.Studio.Protocol;
using Installo.Studio.Server;

namespace Installo.Studio.Tests;

/// <summary>The <c>error.data</c> of a server answer reaches the web UI.</summary>
public class RpcErrorDataTests
{
    [Theory]
    [InlineData(""","data":{"reason":"previewDllMissing"}""", "previewDllMissing")]
    [InlineData("", null)]
    public async Task ErrorData_GoesFromTheServerToTheWebMessage(string dataJson, string? reason)
    {
        using PipePair c2s = await PipePair.CreateAsync();
        using PipePair s2c = await PipePair.CreateAsync();
        using var client = new JsonRpcClient(new JsonRpcChannel(s2c.Reader, c2s.Writer));
        client.Start();

        Task<JsonElement> request = client.RequestAsync("installo/preview", null);
        var server = new JsonRpcChannel(c2s.Reader, s2c.Writer);
        using JsonDocument asked = JsonDocument.Parse((await server.ReadAsync().WaitAsync(TimeSpan.FromSeconds(10)))!);
        JsonElement id = asked.RootElement.GetProperty("id");
        await server.WriteAsync($$$"""{"jsonrpc":"2.0","id":{{{id.GetRawText()}}},"error":{"code":-32010,"message":"no dll"{{{dataJson}}}}}""");

        RpcException ex = await Assert.ThrowsAsync<RpcException>(() => request.WaitAsync(TimeSpan.FromSeconds(10)));
        JsonObject error = JsonNode.Parse(HostMessages.RpcError(id, ex.Code, ex.Message, ex.ErrorData))!["error"]!.AsObject();
        Assert.Equal(-32010, (int?)error["code"]);
        Assert.Equal(reason, (string?)error["data"]?["reason"]);
        Assert.Equal(reason is not null, error.ContainsKey("data"));
    }
}
