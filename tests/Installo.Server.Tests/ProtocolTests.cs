using System.Text;
using System.Text.Json;

namespace Installo.Server.Tests;

public sealed class ProtocolTests
{
    [Fact]
    public async Task Initialize_handshake_reports_capabilities_and_protocol_version()
    {
        await using var client = new TestClient();
        var response = await client.InitializeAsync();
        var result = TestClient.Result(response);

        var caps = result.GetProperty("capabilities");
        Assert.Equal(1, caps.GetProperty("textDocumentSync").GetProperty("change").GetInt32());
        Assert.True(caps.GetProperty("hoverProvider").GetBoolean());
        Assert.True(caps.GetProperty("documentSymbolProvider").GetBoolean());
        Assert.True(caps.TryGetProperty("completionProvider", out _));
        Assert.Equal("utf-16", caps.GetProperty("positionEncoding").GetString());
        Assert.Equal(InstalloServer.ProtocolVersion, result.GetProperty("installo").GetProperty("protocolVersion").GetString());
        Assert.Equal("installo-server", result.GetProperty("serverInfo").GetProperty("name").GetString());
    }

    [Fact]
    public async Task Shutdown_then_exit_stops_the_server_with_code_zero()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();
        var shutdown = await client.RequestAsync("shutdown", "null");
        Assert.Equal(JsonValueKind.Null, TestClient.Result(shutdown).ValueKind);
        await client.NotifyAsync("exit", "null");
        Assert.Equal(0, await client.ServerExit.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Exit_without_shutdown_returns_one()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();
        await client.NotifyAsync("exit", "null");
        Assert.Equal(1, await client.ServerExit.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Server_exits_when_the_input_closes()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();
        Assert.Equal(0, await client.CloseInputAsync());
    }

    [Fact]
    public async Task Requests_before_initialize_are_refused()
    {
        await using var client = new TestClient();
        var response = await client.RequestAsync("textDocument/hover", """{"textDocument":{"uri":"file:///x.yaml"},"position":{"line":0,"character":0}}""");
        Assert.Equal(-32002, response.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Unknown_method_returns_method_not_found()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();
        var response = await client.RequestAsync("installo/nope", "{}");
        Assert.Equal(-32601, response.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Version_request_accepts_the_same_major_and_refuses_another()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();

        var ok = TestClient.Result(await client.RequestAsync("installo/version", """{"protocolVersion":"1.7"}"""));
        Assert.Equal(InstalloServer.ProtocolVersion, ok.GetProperty("protocolVersion").GetString());
        Assert.False(string.IsNullOrEmpty(ok.GetProperty("serverVersion").GetString()));

        var refused = await client.RequestAsync("installo/version", """{"protocolVersion":"2.0"}""");
        var error = refused.GetProperty("error");
        Assert.Equal(-32001, error.GetProperty("code").GetInt32());
        Assert.Contains("mismatch", error.GetProperty("message").GetString());

        // The server keeps working after refusing.
        Assert.True(TestClient.Result(await client.RequestAsync("installo/version", "{}")).TryGetProperty("protocolVersion", out _));
    }

    [Fact]
    public async Task Initialize_with_another_major_version_is_refused()
    {
        await using var client = new TestClient();
        var response = await client.InitializeAsync("""{"protocolVersion":"9.0"}""");
        Assert.Equal(-32001, response.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Malformed_json_returns_a_parse_error_and_the_server_keeps_running()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();

        await client.SendRawAsync("{ this is not json");
        var parseError = await client.WaitForNotificationAsync("$test/nullIdResponse");
        Assert.Equal(-32700, parseError.GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(JsonValueKind.Null, parseError.GetProperty("id").ValueKind);

        await client.SendRawAsync("[1,2,3]");
        await client.SendRawAsync("""{"jsonrpc":"2.0","id":{"x":1},"method":"shutdown"}""");
        var invalidRequests = await WaitForCountAsync(client, 3);
        Assert.All(invalidRequests.Skip(1), m => Assert.Equal(-32600, m.GetProperty("error").GetProperty("code").GetInt32()));

        var version = await client.RequestAsync("installo/version", "{}");
        Assert.True(TestClient.Result(version).TryGetProperty("protocolVersion", out _));
    }

    [Fact]
    public async Task Garbage_between_messages_and_bad_headers_do_not_kill_the_server()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();

        // A header block without Content-Length is skipped, and the next proper message still works.
        await client.SendBytesAsync(Encoding.ASCII.GetBytes("X-Unknown: 1\r\n\r\n"));
        var version = await client.RequestAsync("installo/version", "{}");
        Assert.True(TestClient.Result(version).TryGetProperty("protocolVersion", out _));
    }

    [Fact]
    public async Task A_byte_order_mark_before_the_first_header_is_tolerated()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();

        var body = Encoding.UTF8.GetBytes("""{"jsonrpc":"2.0","id":901,"method":"installo/version","params":{}}""");
        var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n")).Concat(body).ToArray();
        var pending = client.WaitForResponseAsync(901);
        await client.SendBytesAsync(bytes);
        Assert.True(TestClient.Result(await pending).TryGetProperty("protocolVersion", out _));
    }

    [Fact]
    public async Task A_handler_failure_becomes_an_error_response()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();
        var response = await client.RequestAsync("installo/model", """{"path":"Z:\\does\\not\\exist.yaml"}""");
        var error = response.GetProperty("error");
        Assert.Equal(-32602, error.GetProperty("code").GetInt32());
        Assert.Contains("not found", error.GetProperty("message").GetString());
    }

    private static async Task<List<JsonElement>> WaitForCountAsync(TestClient client, int count)
    {
        for (var i = 0; i < 3000; i++)
        {
            var all = client.Notifications("$test/nullIdResponse");
            if (all.Count >= count)
            {
                return all;
            }

            await Task.Delay(10);
        }

        throw new TimeoutException("Expected responses did not arrive.");
    }
}
