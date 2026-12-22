using System.IO.Pipes;
using System.Text.Json;
using Installo.Studio.Protocol;
using Installo.Studio.Server;

namespace Installo.Studio.Tests;

/// <summary>Cancelling a request, the flush before a save, and where a repository server may be found.</summary>
public class CancelAndFlushTests
{
    [Fact]
    public void CancelRpcAndFlushed_CarryTheId()
    {
        Assert.Equal("7", Assert.IsType<CancelRpcMessage>(WebMessageParser.Parse("""{"type":"cancelRpc","id":7}""")).Id.GetRawText());
        Assert.Equal("3", Assert.IsType<FlushedMessage>(WebMessageParser.Parse("""{"type":"flushed","id":3}""")).Id.GetRawText());
        Assert.Null(WebMessageParser.Parse("""{"type":"cancelRpc"}"""));
        Assert.Null(WebMessageParser.Parse("""{"type":"flushed","id":{}}"""));
        Assert.Equal("""{"type":"flush","id":4}""", HostMessages.Flush(4));
    }

    [Fact]
    public async Task CancelledRequest_SendsCancelRequestAndEndsWithTheServersAnswer()
    {
        using var c2s = new AnonymousPipeServerStream(PipeDirection.Out);
        using var c2sRead = new AnonymousPipeClientStream(PipeDirection.In, c2s.ClientSafePipeHandle);
        using var s2c = new AnonymousPipeServerStream(PipeDirection.Out);
        using var s2cRead = new AnonymousPipeClientStream(PipeDirection.In, s2c.ClientSafePipeHandle);
        using var client = new JsonRpcClient(new JsonRpcChannel(s2cRead, c2s));
        client.Start();
        var server = new JsonRpcChannel(c2sRead, s2c);
        using var cancel = new CancellationTokenSource();

        Task<JsonElement> request = client.RequestAsync("installo/build", null, cancel.Token);
        using JsonDocument asked = JsonDocument.Parse((await server.ReadAsync().WaitAsync(TimeSpan.FromSeconds(10)))!);
        string id = asked.RootElement.GetProperty("id").GetRawText();
        await cancel.CancelAsync();
        using JsonDocument cancelled = JsonDocument.Parse((await server.ReadAsync().WaitAsync(TimeSpan.FromSeconds(10)))!);
        Assert.Equal("$/cancelRequest", cancelled.RootElement.GetProperty("method").GetString());
        Assert.Equal(id, cancelled.RootElement.GetProperty("params").GetProperty("id").GetRawText());

        await server.WriteAsync($$$"""{"jsonrpc":"2.0","id":{{{id}}},"error":{"code":-32800,"message":"cancelled"}}""");
        RpcException ex = await Assert.ThrowsAsync<RpcException>(() => request.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(-32800, ex.Code);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("0", false)]
    [InlineData("1", true)]
    public void CurrentFolder_IsSearchedForAServerOnlyForDevelopers(string? developer, bool searched)
    {
        IReadOnlyList<string> roots = ServerLocator.SearchRoots(@"C:\App", @"C:\untrusted", developer);
        Assert.Contains(@"C:\App", roots);
        Assert.Equal(searched, roots.Contains(@"C:\untrusted"));
    }
}
