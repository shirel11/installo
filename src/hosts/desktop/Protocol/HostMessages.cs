using System.Text.Json;
using System.Text.Json.Nodes;
using Installo.Studio.Theming;

namespace Installo.Studio.Protocol;

/// <summary>Builds the JSON the host posts to the web UI.</summary>
internal static class HostMessages
{
    /// <summary>JSON-RPC error code answered when no language server is available.</summary>
    public const int MethodNotFound = -32601;

    /// <summary>The <c>init</c> message, sent after <c>ready</c>, and again when Save As gave the document another uri.</summary>
    public static string Init(string text, int version, string uri, ThemeMessage theme, string locale, bool readOnly) =>
        new JsonObject
        {
            ["type"] = "init",
            ["text"] = text,
            ["version"] = version,
            ["uri"] = uri,
            ["theme"] = ThemeNode(theme),
            ["locale"] = locale,
            ["readOnly"] = readOnly,
        }.ToJsonString();

    /// <summary>The document changed outside the web UI (or the web UI sent a stale version).</summary>
    public static string TextChanged(string text, int version) =>
        new JsonObject { ["type"] = "textChanged", ["text"] = text, ["version"] = version }.ToJsonString();

    /// <summary>Asks the web UI to write what the user typed in the last moment; it answers with <c>flushed</c> and the same id.</summary>
    public static string Flush(int id) => new JsonObject { ["type"] = "flush", ["id"] = id }.ToJsonString();

    /// <summary>The system theme changed.</summary>
    public static string Theme(ThemeMessage theme) =>
        new JsonObject { ["type"] = "theme", ["theme"] = ThemeNode(theme) }.ToJsonString();

    /// <summary>A successful answer to an <c>rpc</c> or <c>pickFiles</c> message.</summary>
    public static string RpcResult(JsonElement id, JsonNode? result) =>
        new JsonObject { ["type"] = "rpcResult", ["id"] = JsonNode.Parse(id.GetRawText()), ["result"] = result }.ToJsonString();

    /// <summary>A failed answer to an <c>rpc</c> message. <paramref name="data"/> is the server's <c>error.data</c>, left out when there is none.</summary>
    public static string RpcError(JsonElement id, int code, string message, JsonElement? data = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };
        if (data is { } d)
        {
            error["data"] = JsonNode.Parse(d.GetRawText());
        }

        return new JsonObject { ["type"] = "rpcResult", ["id"] = JsonNode.Parse(id.GetRawText()), ["error"] = error }.ToJsonString();
    }

    /// <summary>A server notification, for example <c>textDocument/publishDiagnostics</c> or <c>installo/progress</c>.</summary>
    public static string Notification(string method, JsonElement? parameters) =>
        new JsonObject
        {
            ["type"] = "notification",
            ["method"] = method,
            ["params"] = parameters is { } p ? JsonNode.Parse(p.GetRawText()) : null,
        }.ToJsonString();

    /// <summary>The commands this host runs for the web UI's command bar, its auto save setting and the recent projects (newest first).</summary>
    public static string HostState(IEnumerable<string> commands, bool autoSave, IEnumerable<string> recent) =>
        new JsonObject
        {
            ["type"] = "notification",
            ["method"] = "installo/hostState",
            ["params"] = new JsonObject
            {
                ["commands"] = new JsonArray(commands.Select(c => (JsonNode?)JsonValue.Create(c)).ToArray()),
                ["autoSave"] = autoSave,
                ["recent"] = new JsonArray(recent.Select(c => (JsonNode?)JsonValue.Create(c)).ToArray()),
            },
        }.ToJsonString();

    private static JsonObject ThemeNode(ThemeMessage theme)
    {
        var vars = new JsonObject();
        foreach ((string name, string value) in theme.Vars)
        {
            vars[name] = value;
        }

        return new JsonObject { ["kind"] = theme.KindName, ["vars"] = vars };
    }
}
