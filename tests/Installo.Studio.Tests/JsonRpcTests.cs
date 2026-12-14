using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Installo.Studio.Server;

namespace Installo.Studio.Tests;

public class JsonRpcTests
{
    [Fact]
    public async Task Channel_RoundTripsUnicodeWithContentLengthFraming()
    {
        var stream = new MemoryStream();
        var channel = new JsonRpcChannel(stream, stream);
        await channel.WriteAsync("{\"text\":\"\u05E9\u05DC\u05D5\u05DD\"}");
        await channel.WriteAsync("{\"b\":2}");
        stream.Position = 0;
        Assert.Equal("{\"text\":\"\u05E9\u05DC\u05D5\u05DD\"}", await channel.ReadAsync());
        Assert.Equal("{\"b\":2}", await channel.ReadAsync());
        Assert.Null(await channel.ReadAsync());
    }

    [Fact]
    public async Task Channel_IgnoresOtherHeaders()
    {
        byte[] body = "{\"a\":1}"u8.ToArray();
        string head = $"Content-Type: application/vscode-jsonrpc; charset=utf-8\r\nContent-Length: {body.Length}\r\n\r\n";
        var stream = new MemoryStream([.. Encoding.ASCII.GetBytes(head), .. body]);
        Assert.Equal("{\"a\":1}", await new JsonRpcChannel(stream, Stream.Null).ReadAsync());
    }

    [Fact]
    public async Task Channel_MissingContentLengthThrows()
    {
        var stream = new MemoryStream("X-Other: 1\r\n\r\n{}"u8.ToArray());
        await Assert.ThrowsAsync<InvalidDataException>(() => new JsonRpcChannel(stream, Stream.Null).ReadAsync());
    }

    /// <summary>A fake server on in-process pipes: answers requests, reports errors, sends a notification.</summary>
    private static async Task RunFakeServerAsync(Stream fromClient, Stream toClient)
    {
        var channel = new JsonRpcChannel(fromClient, toClient);
        while (await channel.ReadAsync() is { } text)
        {
            using JsonDocument doc = JsonDocument.Parse(text);
            JsonElement root = doc.RootElement;
            string method = root.GetProperty("method").GetString()!;
            if (!root.TryGetProperty("id", out JsonElement id))
            {
                continue;
            }

            if (method == "boom")
            {
                await channel.WriteAsync($$$"""{"jsonrpc":"2.0","id":{{{id.GetRawText()}}},"error":{"code":-32601,"message":"Unknown method"}}""");
            }
            else
            {
                await channel.WriteAsync("""{"jsonrpc":"2.0","method":"installo/progress","params":{"step":1,"total":2}}""");
                await channel.WriteAsync($$$"""{"jsonrpc":"2.0","id":{{{id.GetRawText()}}},"result":{"echo":"{{{method}}}"}}""");
            }
        }
    }

    [Fact]
    public async Task Client_RequestsNotificationsAndErrors()
    {
        using var c2s = new AnonymousPipeServerStream(PipeDirection.Out);
        using var c2sRead = new AnonymousPipeClientStream(PipeDirection.In, c2s.ClientSafePipeHandle);
        using var s2c = new AnonymousPipeServerStream(PipeDirection.Out);
        using var s2cRead = new AnonymousPipeClientStream(PipeDirection.In, s2c.ClientSafePipeHandle);
        Task server = Task.Run(() => RunFakeServerAsync(c2sRead, s2c));

        using var client = new JsonRpcClient(new JsonRpcChannel(s2cRead, c2s));
        var notes = new System.Collections.Concurrent.ConcurrentQueue<string>();
        client.Notification += (m, _) => notes.Enqueue(m);
        client.Start();

        JsonElement r = await client.RequestAsync("ping", new { a = 1 }).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("ping", r.GetProperty("echo").GetString());
        Assert.Contains("installo/progress", notes);

        RpcException ex = await Assert.ThrowsAsync<RpcException>(() => client.RequestAsync("boom", null).WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(-32601, ex.Code);

        c2s.Dispose();
        await server.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
