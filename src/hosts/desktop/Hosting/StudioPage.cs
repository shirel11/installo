using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Installo.Studio.Theming;

namespace Installo.Studio.Hosting;

/// <summary>
/// Builds the page the WebView2 loads: the <c>studio-web</c> <c>index.html</c> made safe (CSP with a per-load nonce,
/// <c>csp-nonce</c> meta, theme variables), or a placeholder when the web UI was not built.
/// </summary>
internal static partial class StudioPage
{
    /// <summary>The virtual host name that maps to the bundled <c>studio-web</c> folder.</summary>
    public const string Host = "studio.installo";

    /// <summary>The origin of the page.</summary>
    public const string Origin = "https://" + Host;

    /// <summary>The URL of the page.</summary>
    public const string IndexUrl = Origin + "/index.html";

    /// <summary>The script injected into every document. It gives the page <c>window.installoHost.postMessage</c> and delivers host messages as <c>message</c> events on <c>window</c>, like a VS Code webview.</summary>
    public const string HostShim = """
        (function () {
          var wv = window.chrome && window.chrome.webview;
          if (!wv) { return; }
          window.installoHost = Object.freeze({ kind: 'desktop', postMessage: function (m) { wv.postMessage(m); } });
          wv.addEventListener('message', function (e) {
            window.dispatchEvent(new MessageEvent('message', { data: e.data }));
          });
          // Undo, redo, save, save as, close, open and new belong to the host (the document and its history live there).
          window.addEventListener('keydown', function (e) {
            if (!e.ctrlKey || e.altKey || e.defaultPrevented) { return; }
            var k = e.key.toLowerCase(), a = null;
            if (k === 'z') { a = e.shiftKey ? 'redo' : 'undo'; }
            else if (k === 'y' && !e.shiftKey) { a = 'redo'; }
            else if (k === 's') { a = e.shiftKey ? 'saveAs' : 'save'; }
            else if (k === 'w' && !e.shiftKey) { a = 'close'; }
            else if (k === 'o' && !e.shiftKey) { a = 'open'; }
            else if (k === 'n' && !e.shiftKey) { a = 'new'; }
            if (a) { e.preventDefault(); wv.postMessage({ type: 'hostKey', action: a }); }
          });
          // A project file dropped on the page opens in the host, unless the web UI handled the drop itself.
          window.addEventListener('dragover', function (e) { if (!e.defaultPrevented) { e.preventDefault(); } });
          window.addEventListener('drop', function (e) {
            if (e.defaultPrevented) { return; }
            e.preventDefault();
            var files = e.dataTransfer && e.dataTransfer.files;
            if (files && files.length > 0) { wv.postMessageWithAdditionalObjects({ type: 'hostDrop' }, files); }
          });
        })();
        """;

    /// <summary>The Content-Security-Policy: scripts and styles need the nonce, everything else comes from the page origin only.</summary>
    public static string BuildCsp(string nonce) =>
        string.Join("; ",
            "default-src 'none'",
            $"script-src 'nonce-{nonce}' {Origin}",
            $"style-src 'nonce-{nonce}' {Origin}",
            $"img-src {Origin} data: blob:",
            $"font-src {Origin} data:",
            $"connect-src {Origin}",
            "base-uri 'none'",
            "form-action 'none'",
            "frame-ancestors 'none'");

    /// <summary>A random 256-bit nonce, base64 encoded.</summary>
    public static string MakeNonce() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    /// <summary>Builds the page. <paramref name="indexHtml"/> is null when the web UI is not bundled.</summary>
    public static string Build(string? indexHtml, string nonce, ThemeMessage theme, string locale)
    {
        string head =
            $"<meta http-equiv=\"Content-Security-Policy\" content=\"{WebUtility.HtmlEncode(BuildCsp(nonce))}\">\n" +
            $"<meta property=\"csp-nonce\" content=\"{nonce}\">\n" +
            $"<style nonce=\"{nonce}\">\n{theme.ToCss()}\n</style>\n";
        if (indexHtml is null)
        {
            return Placeholder(head, nonce, locale);
        }

        string html = CspMetaRegex().Replace(indexHtml, string.Empty);
        html = ScriptTagRegex().Replace(html, m => $"<script nonce=\"{nonce}\"{NonceAttrRegex().Replace(m.Groups[1].Value, string.Empty)}>");
        html = StyleTagRegex().Replace(html, m => $"<style nonce=\"{nonce}\"{NonceAttrRegex().Replace(m.Groups[1].Value, string.Empty)}>");
        // The theme style goes last in <head> so it wins over the defaults declared in studio.css.
        return HeadCloseRegex().IsMatch(html)
            ? HeadCloseRegex().Replace(html, head + "</head>", 1)
            : $"<!DOCTYPE html><html><head>{head}</head><body>{html}</body></html>";
    }

    private static string Placeholder(string head, string nonce, string locale)
    {
        bool he = locale == "he";
        string title = "Installo Studio";
        string body = he
            ? "ממשק הווב של Studio לא נכלל בבנייה הזו. בנו את <code>src/studio-web</code> (<code>npm run build</code>) ובנו את האפליקציה מחדש."
            : "The Studio web UI is not part of this build. Build <code>src/studio-web</code> (<code>npm run build</code>) and rebuild the app.";
        string waiting = he ? "ממתין למארח..." : "Waiting for the host...";
        string connected = he ? "מחובר. גרסת מסמך " : "Connected. Document version ";
        return $$"""
            <!DOCTYPE html>
            <html lang="{{locale}}" dir="{{(he ? "rtl" : "ltr")}}">
            <head>
            <meta charset="utf-8">
            {{head}}<style nonce="{{nonce}}">
            body { font-family: var(--installo-font-family); font-size: var(--installo-font-size); color: var(--installo-fg); background: var(--installo-bg); padding: 2rem; }
            code { font-family: var(--installo-font-mono); }
            </style>
            </head>
            <body>
            <h2>{{title}}</h2>
            <p>{{body}}</p>
            <p id="status">{{waiting}}</p>
            <script nonce="{{nonce}}">
            window.addEventListener("message", function (e) {
              var m = e.data;
              if (m && m.type === "init") {
                document.getElementById("status").textContent = "{{connected}}" + m.version + ", " + m.text.length + " chars.";
              }
            });
            window.installoHost.postMessage({ type: "ready" });
            </script>
            </body>
            </html>
            """;
    }

    [GeneratedRegex("""<meta\b[^>]*http-equiv\s*=\s*["']?Content-Security-Policy["']?[^>]*>""", RegexOptions.IgnoreCase)]
    private static partial Regex CspMetaRegex();

    [GeneratedRegex(@"<script\b([^>]*)>", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptTagRegex();

    [GeneratedRegex(@"<style\b([^>]*)>", RegexOptions.IgnoreCase)]
    private static partial Regex StyleTagRegex();

    [GeneratedRegex("""\snonce\s*=\s*("[^"]*"|'[^']*')""", RegexOptions.IgnoreCase)]
    private static partial Regex NonceAttrRegex();

    [GeneratedRegex(@"</head>", RegexOptions.IgnoreCase)]
    private static partial Regex HeadCloseRegex();
}
