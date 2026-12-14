using System;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Installo.VisualStudio.Core
{
    /// <summary>Inputs for the HTML of the Studio page.</summary>
    public sealed class StudioHtmlOptions
    {
        /// <summary>Content of studio-web <c>index.html</c>, or null when the web UI was not built.</summary>
        public string? IndexHtml { get; set; }

        /// <summary>Random per-load nonce.</summary>
        public string Nonce { get; set; } = string.Empty;

        /// <summary>The initial theme, applied as a static style so the first paint already matches Visual Studio.</summary>
        public ThemeMessage Theme { get; set; } = null!;

        /// <summary>The origin the bundle is served from (defaults to the virtual host).</summary>
        public string Origin { get; set; } = Protocol.Origin;
    }

    /// <summary>Builds the page the WebView2 shows: the studio-web <c>index.html</c> made safe, or a placeholder when it is missing.</summary>
    public static class StudioHtml
    {
        private static readonly Regex CspMeta = new Regex(@"<meta\b[^>]*http-equiv\s*=\s*[""']?Content-Security-Policy[""']?[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex ScriptTag = new Regex(@"<script\b([^>]*)>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex LinkTag = new Regex(@"<link\b([^>]*)>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex NonceAttr = new Regex(@"\snonce\s*=\s*(""[^""]*""|'[^']*')", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex UrlAttr = new Regex(@"\b(src|href)\s*=\s*(""([^""]*)""|'([^']*)')", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex AbsoluteUrl = new Regex(@"^(https?:|data:|blob:|#)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex HeadClose = new Regex(@"</head>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>The Content-Security-Policy: scripts and styles need the nonce, everything else comes from the bundle origin only.</summary>
        public static string BuildCsp(string nonce, string origin)
        {
            return string.Join(
                "; ",
                "default-src 'none'",
                "script-src 'nonce-" + nonce + "' " + origin,
                "style-src 'nonce-" + nonce + "' " + origin,
                "img-src " + origin + " data: blob:",
                "font-src " + origin + " data:",
                "connect-src " + origin);
        }

        /// <summary>A random nonce for the CSP (32 characters from a cryptographic source).</summary>
        public static string MakeNonce()
        {
            const string chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
            var bytes = new byte[32];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }

            var sb = new StringBuilder(32);
            foreach (var b in bytes)
            {
                sb.Append(chars[b % chars.Length]);
            }

            return sb.ToString();
        }

        /// <summary>Builds the page.</summary>
        public static string Build(StudioHtmlOptions o)
        {
            var csp = BuildCsp(o.Nonce, o.Origin);
            var head =
                "<meta http-equiv=\"Content-Security-Policy\" content=\"" + Escape(csp) + "\">\n" +
                "<meta property=\"csp-nonce\" content=\"" + o.Nonce + "\">\n" +
                "<style nonce=\"" + o.Nonce + "\">\n" + o.Theme.ToCss() + "\n</style>\n";

            if (o.IndexHtml == null)
            {
                return Placeholder(o, head);
            }

            var html = CspMeta.Replace(o.IndexHtml, string.Empty);
            html = ScriptTag.Replace(html, m =>
                "<script nonce=\"" + o.Nonce + "\"" + RewriteUrlAttrs(NonceAttr.Replace(m.Groups[1].Value, string.Empty), o.Origin) + ">");
            html = LinkTag.Replace(html, m => "<link" + RewriteUrlAttrs(m.Groups[1].Value, o.Origin) + ">");

            // The theme style goes last in <head> so it wins over the defaults declared in studio.css.
            if (HeadClose.IsMatch(html))
            {
                return HeadClose.Replace(html, head + "</head>", 1);
            }

            return "<!DOCTYPE html><html><head>" + head + "</head><body>" + html + "</body></html>";
        }

        private static string RewriteUrlAttrs(string attrs, string origin)
        {
            return UrlAttr.Replace(attrs, m =>
            {
                var value = m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Value;
                if (AbsoluteUrl.IsMatch(value))
                {
                    return m.Value;
                }

                return m.Groups[1].Value + "=\"" + Escape(origin + "/" + value.TrimStart('.', '/')) + "\"";
            });
        }

        private static string Escape(string s)
        {
            return WebUtility.HtmlEncode(s);
        }

        /// <summary>Page shown when <c>src/studio-web/dist</c> was not built. It also speaks the host protocol minimally.</summary>
        private static string Placeholder(StudioHtmlOptions o, string head)
        {
            return "<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n" + head +
                "<style nonce=\"" + o.Nonce + "\">\n" +
                "body { font-family: var(--installo-font-family); font-size: var(--installo-font-size); color: var(--installo-fg); background: var(--installo-bg); padding: 2rem; }\n" +
                "code { font-family: var(--installo-font-mono); }\n" +
                "</style>\n</head>\n<body>\n" +
                "<h2>Installo Studio</h2>\n" +
                "<p>The Studio web UI is not part of this build of the extension.</p>\n" +
                "<p>Build <code>src/studio-web</code> (<code>npm run build</code>), then build the VSIX again with <code>build.ps1</code>.</p>\n" +
                "<p>Use \"Open With... &gt; Source Code (Text) Editor\" to edit the YAML meanwhile.</p>\n" +
                "<p id=\"status\">Waiting for the host...</p>\n" +
                "<script nonce=\"" + o.Nonce + "\">\n" +
                "const wv = window.chrome && window.chrome.webview;\n" +
                "if (wv) {\n" +
                "  wv.addEventListener('message', (e) => {\n" +
                "    const m = e.data;\n" +
                "    if (m && m.type === 'init') {\n" +
                "      document.getElementById('status').textContent = 'Connected. Document version ' + m.version + ', ' + m.text.length + ' characters.';\n" +
                "    }\n" +
                "  });\n" +
                "  wv.postMessage({ type: 'ready' });\n" +
                "}\n" +
                "</script>\n</body>\n</html>";
        }
    }
}
