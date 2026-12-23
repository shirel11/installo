using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Installo.VisualStudio.Core;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Installo.VisualStudio.Tests
{
    public class StudioSessionTests
    {
        private sealed class FakeHost : IStudioHostServices
        {
            public List<JObject> Posted { get; } = new List<JObject>();
            public List<string> Logs { get; } = new List<string>();
            public List<(string Method, JToken Params)> Requests { get; } = new List<(string, JToken)>();
            public Func<string, JToken, Task<JToken?>> OnRequest { get; set; } = (m, p) => Task.FromResult<JToken?>(new JObject { ["ok"] = true });
            public List<string> Opened { get; } = new List<string>();
            public IReadOnlyList<string> Picked { get; set; } = new string[0];
            public int Revealed { get; private set; } = -1;
            public JArray? Diagnostics { get; set; }

            public void Post(JObject message) => Posted.Add(message);
            public Task<JToken?> RequestAsync(string method, JToken parameters, CancellationToken cancellationToken)
            {
                Requests.Add((method, parameters));
                return OnRequest(method, parameters);
            }

            public void Log(string line) => Logs.Add(line);
            public Task<bool> OpenPathAsync(string fullPath)
            {
                Opened.Add(fullPath);
                return Task.FromResult(true);
            }

            public Task<IReadOnlyList<string>> PickAsync(string kind, bool multiple, string baseFolder, IReadOnlyList<string> accept) => Task.FromResult(Picked);
            public void RevealText(int offset) => Revealed = offset;
            public ThemeMessage CurrentTheme() => new ThemeMessage(ThemeKind.Dark, new Dictionary<string, string> { ["--installo-bg"] = "#1f1f1f" });
            public string Locale => "he";
            public JArray? KnownDiagnostics(string uri) => Diagnostics;
        }

        private static (StudioSession Session, FakeBuffer Buffer, FakeHost Host) Make(string text = "product:\n  name: A\n")
        {
            var b = new FakeBuffer(text);
            var h = new FakeHost();
            return (new StudioSession(b, h), b, h);
        }

        [Fact]
        public async Task StartRequestGoesIntoInitOnce()
        {
            var (s, b, h) = Make();
            StudioSession.RequestStart(b.Uri, "App.sln");
            await s.HandleAsync("{\"type\":\"ready\"}");
            Assert.Equal("App.sln", (string?)Assert.Single(h.Posted)["startProject"]);

            h.Posted.Clear();
            await s.HandleAsync("{\"type\":\"ready\"}");
            Assert.Null(Assert.Single(h.Posted)["startProject"]);
        }

        [Fact]
        public async Task ReadySendsInitWithTheDocumentState()
        {
            var (s, b, h) = Make();
            await s.HandleAsync("{\"type\":\"ready\"}");
            var init = Assert.Single(h.Posted);
            Assert.Equal("init", (string?)init["type"]);
            Assert.Equal(b.Text, (string?)init["text"]);
            Assert.Equal(b.Version, (int)init["version"]!);
            Assert.Equal(b.Uri, (string?)init["uri"]);
            Assert.Equal("he", (string?)init["locale"]);
            Assert.False((bool)init["readOnly"]!);
            Assert.Equal("dark", (string?)init["theme"]!["kind"]);
        }

        [Fact]
        public async Task ReadyAlsoReplaysKnownDiagnostics()
        {
            var (s, b, h) = Make();
            h.Diagnostics = new JArray(new JObject { ["code"] = "INS1006" });
            await s.HandleAsync("{\"type\":\"ready\"}");
            Assert.Equal(2, h.Posted.Count);
            Assert.Equal("textDocument/publishDiagnostics", (string?)h.Posted[1]["method"]);
            Assert.Equal(b.Uri, (string?)h.Posted[1]["params"]!["uri"]);
        }

        [Fact]
        public async Task ApplyEditsChangesTheSharedBufferInOneTransactionAndAnswersWithTextChanged()
        {
            var (s, b, h) = Make("abcdef");
            await s.HandleAsync("{\"type\":\"applyEdits\",\"version\":1,\"edits\":[{\"offset\":0,\"length\":1,\"text\":\"X\"},{\"offset\":5,\"length\":1,\"text\":\"Y\"}]}");
            Assert.Equal("XbcdeY", b.Text);
            Assert.Equal(1, b.Transactions);
            var changed = AssertTextThenResult(h, 1, applied: true);
            Assert.Equal("textChanged", (string?)changed["type"]);
            Assert.Equal("XbcdeY", (string?)changed["text"]);
            Assert.Equal(b.Version, (int)changed["version"]!);
        }

        [Fact]
        public async Task StaleApplyEditsIsIgnoredAndTheCurrentTextIsSent()
        {
            var (s, b, h) = Make("abc");
            b.Type(3, "d"); // the user typed in the text editor: version 2
            h.Posted.Clear();
            await s.HandleAsync("{\"type\":\"applyEdits\",\"version\":1,\"edits\":[{\"offset\":0,\"length\":1,\"text\":\"X\"}]}");
            Assert.Equal("abcd", b.Text);
            var changed = AssertTextThenResult(h, 1, applied: false);
            Assert.Equal("textChanged", (string?)changed["type"]);
            Assert.Equal("abcd", (string?)changed["text"]);
            Assert.Equal(2, (int)changed["version"]!);
        }

        [Fact]
        public async Task OutOfRangeEditAnswersWithTheCurrentText()
        {
            var (s, b, h) = Make("abc");
            await s.HandleAsync("{\"type\":\"applyEdits\",\"version\":1,\"edits\":[{\"offset\":2,\"length\":9,\"text\":\"X\"}]}");
            Assert.Equal("abc", b.Text);
            AssertTextThenResult(h, 1, applied: false);
        }

        [Fact]
        public async Task ARefusedEditIsReportedAsNotApplied()
        {
            var (s, b, h) = Make("abc");
            b.Refuse = true;
            await s.HandleAsync("{\"type\":\"applyEdits\",\"version\":1,\"edits\":[{\"offset\":0,\"length\":1,\"text\":\"X\"}]}");
            AssertTextThenResult(h, 1, applied: false);
        }

        [Fact]
        public async Task TheSameEditSentTwiceIsAppliedOnce()
        {
            var (s, b, h) = Make("abc");
            const string edit = "{\"type\":\"applyEdits\",\"version\":1,\"edits\":[{\"offset\":0,\"length\":0,\"text\":\"X\"}]}";
            await s.HandleAsync(edit);
            h.Posted.Clear();
            await s.HandleAsync(edit);
            Assert.Equal("Xabc", b.Text);
            Assert.Equal(1, b.Transactions);
            AssertTextThenResult(h, 1, applied: false);
        }

        /// <summary>The answer to applyEdits: the current text, then editsResult for the version of the message. Returns the textChanged.</summary>
        private static JObject AssertTextThenResult(FakeHost h, int version, bool applied)
        {
            Assert.Equal(new[] { "textChanged", "editsResult" }, h.Posted.Select(m => (string?)m["type"]).ToArray());
            Assert.Equal(version, (int)h.Posted[1]["version"]!);
            Assert.Equal(applied, (bool)h.Posted[1]["applied"]!);
            return h.Posted[0];
        }

        [Fact]
        public async Task TypingInTheTextEditorSendsTextChanged()
        {
            var (s, b, h) = Make("abc");
            b.Type(0, "Z");
            var m = Assert.Single(h.Posted);
            Assert.Equal("textChanged", (string?)m["type"]);
            Assert.Equal("Zabc", (string?)m["text"]);
            Assert.NotNull(s);
            await Task.CompletedTask;
        }

        [Fact]
        public async Task DisposedSessionStopsListening()
        {
            var (s, b, h) = Make("abc");
            s.Dispose();
            b.Type(0, "Z");
            await s.HandleAsync("{\"type\":\"ready\"}");
            Assert.Empty(h.Posted);
        }

        [Fact]
        public async Task RpcInjectsTheDocumentUriWhenMissingAndKeepsTheId()
        {
            var (s, b, h) = Make();
            await s.HandleAsync("{\"type\":\"rpc\",\"id\":\"req-1\",\"method\":\"installo/model\",\"params\":{\"x\":1}}");
            var (method, p) = Assert.Single(h.Requests);
            Assert.Equal("installo/model", method);
            Assert.Equal(b.Uri, (string?)p["uri"]);
            Assert.Equal(1, (int)p["x"]!);
            var reply = Assert.Single(h.Posted);
            Assert.Equal("rpcResult", (string?)reply["type"]);
            Assert.Equal("req-1", (string?)reply["id"]);
            Assert.True((bool)reply["result"]!["ok"]!);
        }

        [Fact]
        public async Task RpcDoesNotOverrideAnExplicitUriOrMissingParams()
        {
            var (s, b, h) = Make();
            await s.HandleAsync("{\"type\":\"rpc\",\"id\":1,\"method\":\"m\",\"params\":{\"uri\":\"file:///other.yaml\"}}");
            Assert.Equal("file:///other.yaml", (string?)h.Requests[0].Params["uri"]);
            await s.HandleAsync("{\"type\":\"rpc\",\"id\":2,\"method\":\"installo/version\"}");
            Assert.Equal(b.Uri, (string?)h.Requests[1].Params["uri"]);
        }

        [Fact]
        public async Task RpcWithoutAServerAnswersMethodNotFound()
        {
            var (s, _, h) = Make();
            h.OnRequest = (m, p) => throw new RpcException(Protocol.MethodNotFound, "The Installo language server is not running.");
            await s.HandleAsync("{\"type\":\"rpc\",\"id\":9,\"method\":\"installo/build\"}");
            var reply = Assert.Single(h.Posted);
            Assert.Equal(9, (int)reply["id"]!);
            Assert.Equal(-32601, (int)reply["error"]!["code"]!);
            Assert.Null(reply["result"]);
        }

        [Fact]
        public async Task RpcPassesServerErrorCodesThrough()
        {
            var (s, _, h) = Make();
            h.OnRequest = (m, p) => throw new RpcException(-32010, "Sandbox is not installed.");
            await s.HandleAsync("{\"type\":\"rpc\",\"id\":1,\"method\":\"installo/test\"}");
            Assert.Equal(-32010, (int)h.Posted[0]["error"]!["code"]!);
            Assert.Null(h.Posted[0]["error"]!["data"]);
        }

        [Fact]
        public async Task RpcPassesServerErrorDataThrough()
        {
            var (s, _, h) = Make();
            h.OnRequest = (m, p) => throw new RpcException(-32010, "No preview.", new JObject { ["reason"] = "previewDllMissing" });
            await s.HandleAsync("{\"type\":\"rpc\",\"id\":1,\"method\":\"installo/preview\"}");
            Assert.Equal("previewDllMissing", (string?)h.Posted[0]["error"]!["data"]!["reason"]);
        }

        [Fact]
        public async Task UnexpectedRpcFailuresBecomeErrorReplies()
        {
            var (s, _, h) = Make();
            h.OnRequest = (m, p) => throw new InvalidOperationException("boom");
            await s.HandleAsync("{\"type\":\"rpc\",\"id\":1,\"method\":\"x\"}");
            Assert.Equal("boom", (string?)h.Posted[0]["error"]!["message"]);
        }

        [Fact]
        public async Task UnknownMessagesAreLoggedAndIgnored()
        {
            var (s, _, h) = Make();
            await s.HandleAsync("{\"type\":\"launchMissiles\"}");
            Assert.Empty(h.Posted);
            Assert.Contains(h.Logs, l => l.Contains("unknown webview message"));
        }

        [Fact]
        public async Task OpenFileResolvesAgainstTheYamlFolder()
        {
            var (s, _, h) = Make();
            await s.HandleAsync("{\"type\":\"openFile\",\"path\":\"src\\\\app.exe\"}");
            Assert.Equal(@"C:\proj\src\app.exe", h.Opened.Single());
        }

        [Fact]
        public async Task PickFilesAnswersWithPathsRelativeToTheYamlFolder()
        {
            var (s, _, h) = Make();
            h.Picked = new[] { @"C:\proj\bin\app.exe", @"C:\proj", @"C:\other\x.txt" };
            await s.HandleAsync("{\"type\":\"pickFiles\",\"id\":5,\"kind\":\"file\",\"multiple\":true}");
            var reply = Assert.Single(h.Posted);
            Assert.Equal("rpcResult", (string?)reply["type"]);
            Assert.Equal(5, (int)reply["id"]!);
            Assert.Equal(new[] { "bin/app.exe", ".", "../other/x.txt" }, reply["result"]!.Select(t => (string?)t).ToArray());
        }

        [Fact]
        public async Task RevealAndLogAreForwarded()
        {
            var (s, _, h) = Make();
            await s.HandleAsync("{\"type\":\"revealText\",\"offset\":12}");
            await s.HandleAsync("{\"type\":\"log\",\"level\":\"warn\",\"message\":\"careful\"}");
            Assert.Equal(12, h.Revealed);
            Assert.Contains("[studio warn] careful", h.Logs);
        }

        [Fact]
        public void ThemeChangeSendsAThemeMessage()
        {
            var (s, _, h) = Make();
            s.OnThemeChanged();
            var m = Assert.Single(h.Posted);
            Assert.Equal("theme", (string?)m["type"]);
            Assert.Equal("dark", (string?)m["theme"]!["kind"]);
        }

        [Fact]
        public void OnlyDiagnosticsOfThisDocumentAreForwardedButProgressAlwaysIs()
        {
            var (s, b, h) = Make();
            s.OnServerNotification("textDocument/publishDiagnostics", new JObject { ["uri"] = "file:///c%3A/other/installo.yaml" });
            Assert.Empty(h.Posted);
            s.OnServerNotification("textDocument/publishDiagnostics", new JObject { ["uri"] = "file:///c%3A/proj/installo.yaml", ["diagnostics"] = new JArray() });
            s.OnServerNotification("installo/progress", new JObject { ["step"] = 1 });
            Assert.Equal(2, h.Posted.Count);
            Assert.Equal("notification", (string?)h.Posted[0]["type"]);
            Assert.Equal("installo/progress", (string?)h.Posted[1]["method"]);
            Assert.NotNull(b);
        }
    }

    public class StudioHtmlTests
    {
        private static ThemeMessage Theme() => new ThemeMessage(ThemeKind.Dark, new Dictionary<string, string> { ["--installo-bg"] = "#111111" });

        private const string Index =
            "<!doctype html><html><head><meta charset=\"utf-8\"><meta http-equiv=\"Content-Security-Policy\" content=\"default-src *\">" +
            "<link rel=\"stylesheet\" href=\"./assets/studio.css\"><script type=\"module\" nonce=\"old\" src=\"/assets/studio.js\"></script></head><body><div id=\"root\"></div></body></html>";

        [Fact]
        public void CspHasNonceAndNoWildcards()
        {
            var csp = StudioHtml.BuildCsp("NONCE", Protocol.Origin);
            Assert.Contains("script-src 'nonce-NONCE' https://installo-studio.local", csp);
            Assert.Contains("default-src 'none'", csp);
            Assert.DoesNotContain("*", csp);
            Assert.DoesNotContain("unsafe", csp);
        }

        [Fact]
        public void NoncesAreRandomAndLongEnough()
        {
            var a = StudioHtml.MakeNonce();
            Assert.Equal(32, a.Length);
            Assert.NotEqual(a, StudioHtml.MakeNonce());
            Assert.Matches("^[A-Za-z0-9]+$", a);
        }

        [Fact]
        public void RewritesTheBundlePageForTheVirtualHost()
        {
            var html = StudioHtml.Build(new StudioHtmlOptions { IndexHtml = Index, Nonce = "N1", Theme = Theme() });
            Assert.DoesNotContain("default-src *", html);
            Assert.Contains("<script nonce=\"N1\" type=\"module\" src=\"https://installo-studio.local/assets/studio.js\">", html);
            Assert.DoesNotContain("nonce=\"old\"", html);
            Assert.Contains("href=\"https://installo-studio.local/assets/studio.css\"", html);
            Assert.Contains("<meta property=\"csp-nonce\" content=\"N1\">", html);
            Assert.Contains("--installo-bg: #111111;", html);
            Assert.True(html.IndexOf("--installo-bg", StringComparison.Ordinal) < html.IndexOf("</head>", StringComparison.Ordinal));
        }

        [Fact]
        public void AbsoluteUrlsAreLeftAlone()
        {
            var html = StudioHtml.Build(new StudioHtmlOptions
            {
                IndexHtml = "<html><head><link rel=\"icon\" href=\"data:,\"><script src=\"https://cdn.example/x.js\"></script></head></html>",
                Nonce = "N",
                Theme = Theme(),
            });
            Assert.Contains("href=\"data:,\"", html);
            Assert.Contains("src=\"https://cdn.example/x.js\"", html);
        }

        [Fact]
        public void MissingBundleShowsAPlaceholderThatSpeaksTheProtocol()
        {
            var html = StudioHtml.Build(new StudioHtmlOptions { IndexHtml = null, Nonce = "N2", Theme = Theme() });
            Assert.Contains("The Studio web UI is not part of this build", html);
            Assert.Contains("<script nonce=\"N2\">", html);
            Assert.Contains("type: 'ready'", html);
            Assert.Contains("Content-Security-Policy", html);
        }

        [Fact]
        public void PageWithoutHeadIsWrapped()
        {
            var html = StudioHtml.Build(new StudioHtmlOptions { IndexHtml = "<div id=\"root\"></div>", Nonce = "N", Theme = Theme() });
            Assert.StartsWith("<!DOCTYPE html>", html);
            Assert.Contains("<div id=\"root\">", html);
        }
    }

    public class KeyRoutingTests
    {
        [Theory]
        [InlineData(0x09, false, false, false, KeyAction.SendToWebView)] // Tab
        [InlineData(0x09, false, true, false, KeyAction.SendToWebView)] // Shift+Tab
        [InlineData(0x25, false, false, false, KeyAction.SendToWebView)] // Left
        [InlineData(0x28, false, false, false, KeyAction.SendToWebView)] // Down
        [InlineData('Z', true, false, false, KeyAction.SendToWebView)]
        [InlineData('Y', true, false, false, KeyAction.SendToWebView)]
        [InlineData('Z', true, true, false, KeyAction.SendToWebView)]
        [InlineData('C', true, false, false, KeyAction.SendToWebView)]
        [InlineData('S', true, false, false, KeyAction.Save)]
        [InlineData('S', true, true, false, KeyAction.LetVisualStudioHandle)] // Save All stays with VS
        [InlineData(0x09, true, false, false, KeyAction.LetVisualStudioHandle)] // Ctrl+Tab switches documents
        [InlineData(0x70, false, false, false, KeyAction.LetVisualStudioHandle)] // F1
        [InlineData('F', false, false, true, KeyAction.LetVisualStudioHandle)] // Alt+F opens the File menu
        [InlineData('A', false, false, false, KeyAction.LetVisualStudioHandle)] // plain letters use WM_CHAR
        public void Classifies(int vk, bool ctrl, bool shift, bool alt, KeyAction expected)
        {
            Assert.Equal(expected, KeyRouting.Classify(vk, ctrl, shift, alt));
        }
    }

    public class ServerHubParsingTests
    {
        [Fact]
        public void UriComparisonIgnoresEscapingAndCase()
        {
            Assert.True(StudioSession.UriEquals("file:///C:/Proj/installo.yaml", "file:///c%3A/proj/installo.yaml"));
            Assert.False(StudioSession.UriEquals("file:///c:/a.yaml", "file:///c:/b.yaml"));
            Assert.False(StudioSession.UriEquals(null, "file:///c:/b.yaml"));
        }

        [Fact]
        public void RelativePaths()
        {
            Assert.Equal("a/b.txt", PathUtil.RelativeTo(@"C:\proj", @"C:\proj\a\b.txt"));
            Assert.Equal("..", PathUtil.RelativeTo(@"C:\proj\sub", @"C:\proj"));
            Assert.Equal(".", PathUtil.RelativeTo(@"C:\proj\", @"C:\proj"));
            Assert.Equal("with space/x y.txt", PathUtil.RelativeTo(@"C:\proj", @"C:\proj\with space\x y.txt"));
        }
    }
}
