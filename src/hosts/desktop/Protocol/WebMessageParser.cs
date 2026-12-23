using System.Text.Json;
using Installo.Studio.Documents;

namespace Installo.Studio.Protocol;

/// <summary>Validates untrusted JSON from the web UI. Anything that is not a well-formed known message is rejected.</summary>
internal static class WebMessageParser
{
    /// <summary>Largest accepted message, in characters (guards against a runaway page).</summary>
    public const int MaxMessageLength = 16 * 1024 * 1024;

    /// <summary>Parses a message. Returns null when it is not valid JSON, not an object, unknown, or has bad fields.</summary>
    public static WebMessage? Parse(string json)
    {
        if (string.IsNullOrEmpty(json) || json.Length > MaxMessageLength)
        {
            return null;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out JsonElement type) || type.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            return type.GetString() switch
            {
                "ready" => new ReadyMessage(),
                "hostKey" => Str(root, "action") is "undo" or "redo" or "save" or "saveAs" or "close" or "open" or "new" ? new HostKeyMessage(Str(root, "action")!) : null,
                "hostCommand" => ParseHostCommand(root),
                "hostDrop" => new HostDropMessage(),
                "applyEdits" => ParseApplyEdits(root),
                "rpc" => ParseRpc(root),
                "cancelRpc" => TryId(root, out JsonElement cancelled) ? new CancelRpcMessage(cancelled) : null,
                "flushed" => TryId(root, out JsonElement flushed) ? new FlushedMessage(flushed) : null,
                "openFile" => root.TryGetProperty("path", out JsonElement p) && p.ValueKind == JsonValueKind.String
                    ? new OpenFileMessage(p.GetString()!)
                    : null,
                "pickFiles" => ParsePick(root),
                "revealText" => TryInt(root, "offset", out int offset) ? new RevealTextMessage(offset) : null,
                "log" => root.TryGetProperty("message", out JsonElement m) && m.ValueKind == JsonValueKind.String
                    ? new LogMessage(Str(root, "level") ?? "info", m.GetString()!)
                    : null,
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static readonly string[] HostCommands =
        ["new", "open", "save", "saveAs", "close", "undo", "redo", "diff", "preview", "restartServer", "exit", "autoSave", "openRecent", "clearRecent"];

    private static WebMessage? ParseHostCommand(JsonElement root)
    {
        if (Str(root, "action") is not { } action || !HostCommands.Contains(action))
        {
            return null;
        }

        bool? value = root.TryGetProperty("value", out JsonElement v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.ValueKind == JsonValueKind.True : null;
        string? path = Str(root, "path");
        if (action == "openRecent" && string.IsNullOrEmpty(path))
        {
            return null;
        }

        if (action == "autoSave" && value is null)
        {
            return null;
        }

        return new HostCommandMessage(action, path, value);
    }

    private static WebMessage? ParseApplyEdits(JsonElement root)
    {
        if (!TryInt(root, "version", out int version) || !root.TryGetProperty("edits", out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var edits = new List<TextEdit>();
        foreach (JsonElement e in arr.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object || !TryInt(e, "offset", out int offset) || !TryInt(e, "length", out int length)
                || offset < 0 || length < 0 || Str(e, "text") is not { } text)
            {
                return null;
            }

            edits.Add(new TextEdit(offset, length, text));
        }

        return new ApplyEditsMessage(version, edits);
    }

    private static WebMessage? ParseRpc(JsonElement root)
    {
        if (!TryId(root, out JsonElement id) || Str(root, "method") is not { Length: > 0 } method)
        {
            return null;
        }

        JsonElement? parameters = root.TryGetProperty("params", out JsonElement p) ? p.Clone() : null;
        return new RpcMessage(id, method, parameters);
    }

    private static WebMessage? ParsePick(JsonElement root)
    {
        if (!TryId(root, out JsonElement id))
        {
            return null;
        }

        string? kind = Str(root, "kind");
        if (kind is not ("file" or "folder"))
        {
            return null;
        }

        bool multiple = root.TryGetProperty("multiple", out JsonElement m) && m.ValueKind == JsonValueKind.True;
        return new PickFilesMessage(id, kind == "folder", multiple, ParseAccept(root));
    }

    /// <summary>The <c>accept</c> list of a file picker: extensions of letters and digits (at most 12, each at most 8 long). Anything else is dropped.</summary>
    private static List<string> ParseAccept(JsonElement root)
    {
        var list = new List<string>();
        if (!root.TryGetProperty("accept", out JsonElement a) || a.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (JsonElement e in a.EnumerateArray())
        {
            if (list.Count < 12 && e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 and <= 8 } ext && ext.All(char.IsAsciiLetterOrDigit))
            {
                list.Add(ext.ToLowerInvariant());
            }
        }

        return list;
    }

    private static bool TryId(JsonElement root, out JsonElement id)
    {
        id = default;
        if (!root.TryGetProperty("id", out JsonElement raw) || raw.ValueKind is not (JsonValueKind.Number or JsonValueKind.String))
        {
            return false;
        }

        id = raw.Clone();
        return true;
    }

    private static bool TryInt(JsonElement obj, string name, out int value)
    {
        value = 0;
        return obj.TryGetProperty(name, out JsonElement e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out value);
    }

    private static string? Str(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out JsonElement e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
}
