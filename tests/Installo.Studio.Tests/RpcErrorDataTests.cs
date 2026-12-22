using System.IO.Pipes;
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
        using var c2s = new AnonymousPipeServerStream(PipeDirection.Out);
        using var c2sRead = new AnonymousPipeClientStream(PipeDirection.In, c2s.ClientSafePipeHandle);
        using var s2c = new AnonymousPipeServerStream(PipeDirection.Out);
        using var s2cRead = new AnonymousPipeClientStream(PipeDirection.In, s2c.ClientSafePipeHandle);
        using var client = new JsonRpcClient(new JsonRpcChannel(s2cRead, c2s));
        client.Start();

        Task<JsonElement> request = client.RequestAsync("installo/preview", null);
        var server = new JsonRpcChannel(c2sRead, s2c);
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
