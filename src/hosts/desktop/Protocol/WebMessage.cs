using System.Text.Json;
using Installo.Studio.Documents;

namespace Installo.Studio.Protocol;

/// <summary>A validated message from the web UI (see docs/studio-host-protocol.md).</summary>
internal abstract record WebMessage;

/// <summary>The web UI loaded and listens.</summary>
internal sealed record ReadyMessage : WebMessage;

/// <summary>Apply these edits to the text of <see cref="Version"/> as one undo step.</summary>
internal sealed record ApplyEditsMessage(int Version, IReadOnlyList<TextEdit> Edits) : WebMessage;

/// <summary>Forward a request to <c>installo serve</c>. <see cref="Id"/> is a cloned JSON number or string.</summary>
internal sealed record RpcMessage(JsonElement Id, string Method, JsonElement? Params) : WebMessage;

/// <summary>Cancel a running <see cref="RpcMessage"/> with this id.</summary>
internal sealed record CancelRpcMessage(JsonElement Id) : WebMessage;

/// <summary>The answer to a <c>flush</c>: everything the user typed is in the document.</summary>
internal sealed record FlushedMessage(JsonElement Id) : WebMessage;

/// <summary>Open a file relative to the YAML folder.</summary>
internal sealed record OpenFileMessage(string Path) : WebMessage;

/// <summary>Show a native picker. The answer is an <c>rpcResult</c> with the same id. <c>Accept</c> lists the file extensions (no dot, letters and digits only) a file picker is limited to; empty offers all files.</summary>
internal sealed record PickFilesMessage(JsonElement Id, bool Folder, bool Multiple, IReadOnlyList<string>? Accept = null) : WebMessage;

/// <summary>Show the YAML text at an offset.</summary>
internal sealed record RevealTextMessage(int Offset) : WebMessage;

/// <summary>A log line from the web UI.</summary>
internal sealed record LogMessage(string Level, string Message) : WebMessage;

/// <summary>
/// A shortcut pressed inside the page (sent by the host's own injected script, not by the web UI). <see cref="Action"/> is
/// one of <c>undo</c>, <c>redo</c>, <c>save</c>, <c>saveAs</c>, <c>close</c>, <c>open</c> and <c>new</c>.
/// </summary>
internal sealed record HostKeyMessage(string Action) : WebMessage;

/// <summary>
/// A command of the web UI's command bar that the host owns (files, dialogs, its settings). <see cref="Path"/> is the recent project
/// for <c>openRecent</c> (it must be in the recent list) and <see cref="Value"/> is the new setting for <c>autoSave</c>.
/// </summary>
internal sealed record HostCommandMessage(string Action, string? Path, bool? Value) : WebMessage;

/// <summary>Files were dropped on the page (the paths arrive as additional WebView2 objects, not in the JSON).</summary>
internal sealed record HostDropMessage : WebMessage;
