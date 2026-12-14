import { randomBytes } from "node:crypto";
import { ThemeMessage, themeCss } from "./theme";

/** Inputs for building the HTML of the Studio webview. */
export interface HtmlOptions {
  /** Content of studio-web `index.html`, or undefined when the web UI was not built. */
  indexHtml: string | undefined;
  /** Random per-load nonce. */
  nonce: string;
  /** `webview.cspSource`. */
  cspSource: string;
  /** Maps a path relative to the bundle folder to a webview URI string. */
  toUri(relative: string): string;
  /** The initial theme, applied as a static style so the first paint already matches VS Code. */
  theme: ThemeMessage;
}

/** The Content-Security-Policy: scripts need the nonce, everything else comes from the webview source only. */
export function buildCsp(nonce: string, cspSource: string): string {
  return [
    "default-src 'none'",
    `script-src 'nonce-${nonce}' ${cspSource}`,
    `style-src 'nonce-${nonce}' ${cspSource}`,
    `img-src ${cspSource} data: blob:`,
    `font-src ${cspSource} data:`,
    `connect-src ${cspSource}`,
  ].join("; ");
}

/** Random nonce for the CSP. */
export function makeNonce(): string {
  const chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
  const bytes = randomBytes(32);
  return Array.from(bytes, (b) => chars[b % chars.length]).join("");
}

const escapeHtml = (s: string): string => s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");

function rewriteUrlAttrs(attrs: string, toUri: (relative: string) => string): string {
  return attrs.replace(/\b(src|href)\s*=\s*("([^"]*)"|'([^']*)')/gi, (match, name: string, _q: string, dq?: string, sq?: string) => {
    const value = dq ?? sq ?? "";
    if (/^(https?:|data:|blob:|#|vscode-)/i.test(value)) {
      return match;
    }
    return `${name}="${escapeHtml(toUri(value.replace(/^(\.\/|\/)+/, "")))}"`;
  });
}

/** Builds the page: the studio-web index.html made safe for a webview, or a placeholder when it is missing. */
export function buildStudioHtml(o: HtmlOptions): string {
  const csp = buildCsp(o.nonce, o.cspSource);
  const head =
    `<meta http-equiv="Content-Security-Policy" content="${escapeHtml(csp)}">\n` +
    `<meta property="csp-nonce" content="${o.nonce}">\n` +
    `<style nonce="${o.nonce}">\n${themeCss(o.theme)}\n</style>\n`;
  if (o.indexHtml === undefined) {
    return placeholderHtml(o, head);
  }
  let html = o.indexHtml.replace(/<meta\b[^>]*http-equiv\s*=\s*["']?Content-Security-Policy["']?[^>]*>/gi, "");
  html = html.replace(/<script\b([^>]*)>/gi, (_m, attrs: string) => {
    const clean = attrs.replace(/\snonce\s*=\s*("[^"]*"|'[^']*')/gi, "");
    return `<script nonce="${o.nonce}"${rewriteUrlAttrs(clean, o.toUri)}>`;
  });
  html = html.replace(/<link\b([^>]*)>/gi, (_m, attrs: string) => `<link${rewriteUrlAttrs(attrs, o.toUri)}>`);
  // The theme style goes last in <head> so it wins over the defaults declared in studio.css.
  if (/<\/head>/i.test(html)) {
    return html.replace(/<\/head>/i, `${head}</head>`);
  }
  return `<!DOCTYPE html><html><head>${head}</head><body>${html}</body></html>`;
}

/** Page shown when `generated/studio/index.html` does not exist. It also speaks the host protocol minimally. */
function placeholderHtml(o: HtmlOptions, head: string): string {
  return `<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
${head}<style nonce="${o.nonce}">
body { font-family: var(--vscode-font-family); color: var(--vscode-editor-foreground); background: var(--vscode-editor-background); padding: 2rem; }
code { font-family: var(--vscode-editor-font-family); }
</style>
</head>
<body>
<h2>Installo Studio</h2>
<p>The Studio web UI is not part of this build of the extension.</p>
<p>Build <code>src/studio-web</code> (<code>npm run build</code>), then run <code>npm run copy-assets</code> in <code>src/hosts/vscode</code> and reload this window.</p>
<p>Use the "Open as text" button in the editor toolbar to edit the YAML meanwhile.</p>
<p id="status">Waiting for the host...</p>
<script nonce="${o.nonce}">
const vscode = acquireVsCodeApi();
window.addEventListener("message", (e) => {
  const m = e.data;
  if (m && m.type === "init") {
    document.getElementById("status").textContent = "Connected. Document version " + m.version + ", " + m.text.length + " characters.";
  }
});
vscode.postMessage({ type: "ready" });
</script>
</body>
</html>`;
}
