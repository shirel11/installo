using System.Text.Json;
using System.Text.Json.Serialization;

namespace Installo.Server.Protocol;

/// <summary>JSON-RPC and LSP error codes used by the server.</summary>
public static class RpcErrors
{
    /// <summary>The message was not valid JSON.</summary>
    public const int ParseError = -32700;
    /// <summary>The message was not a valid request object.</summary>
    public const int InvalidRequest = -32600;
    /// <summary>The method does not exist.</summary>
    public const int MethodNotFound = -32601;
    /// <summary>The parameters are missing or wrong.</summary>
    public const int InvalidParams = -32602;
    /// <summary>The handler failed unexpectedly.</summary>
    public const int InternalError = -32603;
    /// <summary>A request arrived before <c>initialize</c>.</summary>
    public const int ServerNotInitialized = -32002;
    /// <summary>The client's protocol major version differs from the server's.</summary>
    public const int VersionMismatch = -32001;
    /// <summary>The request was cancelled (LSP <c>RequestCancelled</c>).</summary>
    public const int RequestCancelled = -32800;
    /// <summary>The operation ran but failed for a reason that the client can show (for example a missing tool).</summary>
    public const int OperationFailed = -32010;
}

/// <summary>An error that becomes a JSON-RPC error response.</summary>
public sealed class RpcException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="code">JSON-RPC error code, see <see cref="RpcErrors"/>.</param>
    /// <param name="message">Human readable message.</param>
    /// <param name="data">Optional extra data sent to the client.</param>
    public RpcException(int code, string message, object? data = null)
        : base(message)
    {
        Code = code;
        Details = data;
    }

    /// <summary>JSON-RPC error code.</summary>
    public int Code { get; }

    /// <summary>Optional structured details.</summary>
    public object? Details { get; }
}

/// <summary>Shared JSON settings: camelCase names, string enums, no nulls.</summary>
public static class RpcJson
{
    /// <summary>Options used for every message and for the <c>installo/model</c> result.</summary>
    public static JsonSerializerOptions Options { get; } = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = false,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return options;
    }

    /// <summary>Reads a string property of an object, or null when absent or not a string.</summary>
    public static string? GetString(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    /// <summary>Reads a boolean property of an object, or <paramref name="fallback"/>.</summary>
    public static bool GetBool(this JsonElement element, string name, bool fallback = false) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean()
            : fallback;

    /// <summary>Reads an integer property of an object, or <paramref name="fallback"/>.</summary>
    public static int GetInt(this JsonElement element, string name, int fallback = 0) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i)
            ? i
            : fallback;

    /// <summary>Reads an object property, or an undefined element when absent.</summary>
    public static JsonElement GetObject(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var v) ? v : default;
}

