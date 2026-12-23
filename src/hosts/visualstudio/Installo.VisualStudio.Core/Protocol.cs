using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Installo.VisualStudio.Core
{
    /// <summary>One edit of an <c>applyEdits</c> message: UTF-16 offsets into the text of the stated version.</summary>
    public sealed class TextEditSpec
    {
        /// <summary>Creates an edit.</summary>
        public TextEditSpec(int offset, int length, string text)
        {
            Offset = offset;
            Length = length;
            Text = text;
        }

        /// <summary>Start offset (UTF-16 code units).</summary>
        public int Offset { get; }

        /// <summary>Number of code units replaced.</summary>
        public int Length { get; }

        /// <summary>The replacement text.</summary>
        public string Text { get; }
    }

    /// <summary>Kinds of messages the web UI sends to the host (docs/studio-host-protocol.md).</summary>
    public enum WebMessageType
    {
        /// <summary>The web UI loaded and listens.</summary>
        Ready,

        /// <summary>Apply text edits as one undo step.</summary>
        ApplyEdits,

        /// <summary>Forward a request to <c>installo serve</c>.</summary>
        Rpc,

        /// <summary>Cancel a running request.</summary>
        CancelRpc,

        /// <summary>The answer to a <c>flush</c>: everything the user typed is in the document.</summary>
        Flushed,

        /// <summary>Open a file in the IDE.</summary>
        OpenFile,

        /// <summary>Show a native picker.</summary>
        PickFiles,

        /// <summary>Show the YAML text editor at an offset.</summary>
        RevealText,

        /// <summary>Write to the host output pane.</summary>
        Log,
    }

    /// <summary>A validated message from the web UI. Only the fields of <see cref="Type"/> are meaningful.</summary>
    public sealed class WebMessage
    {
        /// <summary>The message kind.</summary>
        public WebMessageType Type { get; set; }

        /// <summary>The document version the edits were computed against (applyEdits).</summary>
        public double Version { get; set; }

        /// <summary>The edits (applyEdits).</summary>
        public IReadOnlyList<TextEditSpec> Edits { get; set; } = Array.Empty<TextEditSpec>();

        /// <summary>Request id, kept as sent (number or string) so the answer carries the same token (rpc, cancelRpc, flushed, pickFiles).</summary>
        public JToken? Id { get; set; }

        /// <summary>The method (rpc).</summary>
        public string Method { get; set; } = string.Empty;

        /// <summary>The params (rpc), may be null.</summary>
        public JToken? Params { get; set; }

        /// <summary>Relative path (openFile).</summary>
        public string Path { get; set; } = string.Empty;

        /// <summary><c>file</c> or <c>folder</c> (pickFiles).</summary>
        public string Kind { get; set; } = "file";

        /// <summary>Whether several items may be picked (pickFiles).</summary>
        public bool Multiple { get; set; }

        /// <summary>The file extensions a file picker is limited to, letters and digits only (pickFiles). Empty offers all files.</summary>
        public IReadOnlyList<string> Accept { get; set; } = Array.Empty<string>();

        /// <summary>Offset (revealText).</summary>
        public int Offset { get; set; }

        /// <summary>Log level (log).</summary>
        public string Level { get; set; } = "info";

        /// <summary>Log message (log).</summary>
        public string Message { get; set; } = string.Empty;
    }

    /// <summary>Protocol constants and the validator for untrusted web messages.</summary>
    public static class Protocol
    {
        /// <summary>Protocol version of <c>installo serve</c> this client speaks (src/Installo.Server/PROTOCOL.md).</summary>
        public const string ServerProtocolVersion = "1.0";

        /// <summary>JSON-RPC error code answered when no language server is available.</summary>
        public const int MethodNotFound = -32601;

        /// <summary>JSON-RPC error code of a request that was cancelled.</summary>
        public const int RequestCancelled = -32800;

        /// <summary>The host name the web UI is served from (virtual host mapping).</summary>
        public const string VirtualHost = "installo-studio.local";

        /// <summary>The origin of the web UI.</summary>
        public const string Origin = "https://" + VirtualHost;

        /// <summary>Largest message accepted from the web UI, in characters. Protects the host from runaway payloads.</summary>
        public const int MaxMessageLength = 16 * 1024 * 1024;

        /// <summary>
        /// Validates an untrusted message. Returns null when it is not a known, well formed message.
        /// </summary>
        public static WebMessage? Parse(string? json)
        {
            if (string.IsNullOrEmpty(json) || json!.Length > MaxMessageLength)
            {
                return null;
            }

            JObject raw;
            try
            {
                raw = JObject.Parse(json);
            }
            catch (JsonException)
            {
                return null;
            }

            var type = raw["type"];
            if (type == null || type.Type != JTokenType.String)
            {
                return null;
            }

            switch ((string)type!)
            {
                case "ready":
                    return new WebMessage { Type = WebMessageType.Ready };

                case "applyEdits":
                    return ParseApplyEdits(raw);

                case "rpc":
                    {
                        var id = raw["id"];
                        var method = raw["method"];
                        if (!IsId(id) || method == null || method.Type != JTokenType.String)
                        {
                            return null;
                        }

                        var p = raw["params"];
                        return new WebMessage
                        {
                            Type = WebMessageType.Rpc,
                            Id = id,
                            Method = (string)method!,
                            Params = p == null || p.Type == JTokenType.Null ? null : p,
                        };
                    }

                case "cancelRpc":
                case "flushed":
                    return IsId(raw["id"])
                        ? new WebMessage { Type = (string)type! == "flushed" ? WebMessageType.Flushed : WebMessageType.CancelRpc, Id = raw["id"] }
                        : null;

                case "openFile":
                    {
                        var path = raw["path"];
                        return path != null && path.Type == JTokenType.String
                            ? new WebMessage { Type = WebMessageType.OpenFile, Path = (string)path! }
                            : null;
                    }

                case "pickFiles":
                    {
                        var id = raw["id"];
                        var kind = raw["kind"];
                        if (!IsId(id) || kind == null || kind.Type != JTokenType.String)
                        {
                            return null;
                        }

                        var k = (string)kind!;
                        if (k != "file" && k != "folder")
                        {
                            return null;
                        }

                        return new WebMessage
                        {
                            Type = WebMessageType.PickFiles,
                            Id = id,
                            Kind = k,
                            Multiple = raw["multiple"]?.Type == JTokenType.Boolean && (bool)raw["multiple"]!,
                            Accept = ParseAccept(raw["accept"]),
                        };
                    }

                case "revealText":
                    {
                        var offset = raw["offset"];
                        return IsInteger(offset)
                            ? new WebMessage { Type = WebMessageType.RevealText, Offset = (int)Math.Min(int.MaxValue, (long)offset!) }
                            : null;
                    }

                case "log":
                    {
                        var message = raw["message"];
                        if (message == null || message.Type != JTokenType.String)
                        {
                            return null;
                        }

                        var level = raw["level"];
                        return new WebMessage
                        {
                            Type = WebMessageType.Log,
                            Message = (string)message!,
                            Level = level != null && level.Type == JTokenType.String ? (string)level! : "info",
                        };
                    }

                default:
                    return null;
            }
        }

        private static IReadOnlyList<string> ParseAccept(JToken? raw)
        {
            var list = new List<string>();
            foreach (var e in raw as JArray ?? new JArray())
            {
                if (list.Count < 12 && e.Type == JTokenType.String && Regex.IsMatch((string)e!, "^[A-Za-z0-9]{1,8}\\z"))
                {
                    list.Add(((string)e!).ToLowerInvariant());
                }
            }

            return list;
        }

        /// <summary>The <c>Filter</c> of a Win32 file dialog for an accept list, or an empty string (all files) when the list is empty.</summary>
        public static string DialogFilter(IReadOnlyList<string> accept)
        {
            var patterns = string.Join(";", accept.Select(e => "*." + e));
            return patterns.Length == 0 ? string.Empty : patterns + "|" + patterns + "|All files (*.*)|*.*";
        }

        private static WebMessage? ParseApplyEdits(JObject raw)
        {
            var version = raw["version"];
            var edits = raw["edits"] as JArray;
            if (version == null || (version.Type != JTokenType.Integer && version.Type != JTokenType.Float) || edits == null)
            {
                return null;
            }

            var list = new List<TextEditSpec>();
            foreach (var e in edits)
            {
                if (!(e is JObject))
                {
                    return null;
                }

                var offset = e["offset"];
                var length = e["length"];
                var text = e["text"];
                if ( !IsInteger(offset) || !IsInteger(length) || text == null || text.Type != JTokenType.String)
                {
                    return null;
                }

                // Values outside the int range are clamped to -1 / int.MaxValue: the edit applier rejects them
                // as out of range and the host answers with the current text (same as the VS Code host).
                list.Add(new TextEditSpec(Clamp((long)offset!), Clamp((long)length!), (string)text!));
            }

            return new WebMessage { Type = WebMessageType.ApplyEdits, Version = (double)version, Edits = list };
        }

        private static int Clamp(long v)
        {
            return v < 0 ? -1 : v > int.MaxValue ? int.MaxValue : (int)v;
        }

        private static bool IsId(JToken? t)
        {
            return t != null && (t.Type == JTokenType.Integer || t.Type == JTokenType.String);
        }

        private static bool IsInteger(JToken? t)
        {
            return t != null && t.Type == JTokenType.Integer;
        }

        /// <summary>True for the sources the host accepts messages from: the virtual host, or a page loaded from a string.</summary>
        public static bool IsTrustedSource(string? source)
        {
            if (string.IsNullOrEmpty(source) || source == "about:blank")
            {
                return true;
            }

            return source!.Equals(Origin, StringComparison.OrdinalIgnoreCase)
                || source.StartsWith(Origin + "/", StringComparison.OrdinalIgnoreCase);
        }
    }
}

