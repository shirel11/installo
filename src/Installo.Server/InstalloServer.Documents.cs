using System.Text.Json;
using Installo.Server.Language;
using Installo.Server.Protocol;

namespace Installo.Server;

public sealed partial class InstalloServer
{
    private void DidOpen(JsonElement p)
    {
        var document = p.GetObject("textDocument");
        if (document.GetString("uri") is not { } uri)
        {
            Log("didOpen without a uri");
            return;
        }

        _documents[uri] = new TextDocument(document.GetString("text") ?? "", document.GetInt("version"));
        ScheduleDiagnostics(uri, immediate: true);
    }

    private void DidChange(JsonElement p)
    {
        var document = p.GetObject("textDocument");
        if (document.GetString("uri") is not { } uri || !_documents.TryGetValue(uri, out var current))
        {
            Log("didChange for a document that is not open");
            return;
        }

        var changes = new List<(TextRange? Range, string Text)>();
        if (p.TryGetProperty("contentChanges", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var change in list.EnumerateArray())
            {
                TextRange? range = null;
                if (change.TryGetProperty("range", out var r) && r.ValueKind == JsonValueKind.Object)
                {
                    range = new TextRange(ReadPosition(r.GetObject("start")), ReadPosition(r.GetObject("end")));
                }

                changes.Add((range, change.GetString("text") ?? ""));
            }
        }

        _documents[uri] = current.Apply(changes, document.GetInt("version", current.Version + 1));
        ScheduleDiagnostics(uri, immediate: false);
    }

    private async Task DidCloseAsync(JsonElement p)
    {
        if (p.GetObject("textDocument").GetString("uri") is not { } uri)
        {
            return;
        }

        _documents.TryRemove(uri, out _);
        if (_diagnosticTimers.TryRemove(uri, out var timer))
        {
            await timer.CancelAsync().ConfigureAwait(false);
        }

        // An empty list clears the problems of a closed file.
        await SendNotificationAsync("textDocument/publishDiagnostics", new { uri, diagnostics = Array.Empty<object>() }).ConfigureAwait(false);
    }

    private static TextPosition ReadPosition(JsonElement position) => new(position.GetInt("line"), position.GetInt("character"));

    /// <summary>Recomputes the diagnostics of a document: at once, or after the debounce time when edits keep coming.</summary>
    private void ScheduleDiagnostics(string uri, bool immediate)
    {
        var cts = new CancellationTokenSource();
        if (_diagnosticTimers.TryGetValue(uri, out var old))
        {
            old.Cancel();
        }

        _diagnosticTimers[uri] = cts;
        var task = Task.Run(async () =>
        {
            try
            {
                if (!immediate)
                {
                    await Task.Delay(_options.DiagnosticsDebounce, cts.Token).ConfigureAwait(false);
                }

                await PublishDiagnosticsAsync(uri, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // A newer edit replaced this run.
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Log($"diagnostics for {uri} failed: {ex}");
            }
        });
        _running[task] = 0;
        _ = task.ContinueWith(t => _running.TryRemove(t, out _), TaskScheduler.Default);
    }

    private async Task PublishDiagnosticsAsync(string uri, CancellationToken ct)
    {
        if (!_documents.TryGetValue(uri, out var document))
        {
            return;
        }

        var analysis = DocumentAnalyzer.Analyze(document.Text, PathOf(uri), ct);
        ct.ThrowIfCancellationRequested();
        if (!_documents.TryGetValue(uri, out var latest) || !ReferenceEquals(latest, document))
        {
            return;
        }

        var diagnostics = analysis.Diagnostics.Select(d => Lsp.ToJson(d, document, _options.DocsBaseUrl)).ToList();
        await SendNotificationAsync("textDocument/publishDiagnostics", new { uri, version = document.Version, diagnostics }).ConfigureAwait(false);
    }

    private object? Hover(JsonElement p)
    {
        var (uri, position) = ReadTextDocumentPosition(p);
        return uri is not null && _documents.TryGetValue(uri, out var document)
            ? HoverProvider.Hover(document, position, SchemaIndex.Embedded)
            : null;
    }

    private object Completion(JsonElement p)
    {
        var (uri, position) = ReadTextDocumentPosition(p);
        if (uri is null || !_documents.TryGetValue(uri, out var document))
        {
            return new { isIncomplete = false, items = Array.Empty<object>() };
        }

        var directory = Path.GetDirectoryName(PathOf(uri));
        return CompletionProvider.Complete(document, position, SchemaIndex.Embedded, directory);
    }

    private object DocumentSymbols(JsonElement p) =>
        p.GetObject("textDocument").GetString("uri") is { } uri && _documents.TryGetValue(uri, out var document)
            ? SymbolProvider.Symbols(document)
            : Array.Empty<object>();

    private static (string? Uri, TextPosition Position) ReadTextDocumentPosition(JsonElement p) =>
        (p.GetObject("textDocument").GetString("uri"), ReadPosition(p.GetObject("position")));

    /// <summary>Converts a <c>file:</c> URI to a path. Other schemes (untitled documents) map to a placeholder in the working folder.</summary>
    internal static string PathOf(string uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.IsFile
            ? parsed.LocalPath
            : Path.Combine(Environment.CurrentDirectory, "untitled.yaml");
}

