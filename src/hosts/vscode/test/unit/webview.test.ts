import * as assert from "node:assert/strict";
import { describe, it } from "node:test";
import { parseWebMessage } from "../../src/protocol";
import { buildCsp, buildStudioHtml } from "../../src/webviewHtml";
import { buildTheme } from "../../src/theme";

const opts = (indexHtml?: string) => ({
  indexHtml,
  nonce: "N0NC3",
  cspSource: "https://x.vscode-cdn.net",
  toUri: (r: string) => `https://x.vscode-cdn.net/studio/${r}`,
  theme: buildTheme(2),
});

describe("buildStudioHtml", () => {
  it("has a strict CSP with nonce and cspSource only", () => {
    const csp = buildCsp("N0NC3", "https://x.vscode-cdn.net");
    assert.match(csp, /default-src 'none'/);
    assert.match(csp, /script-src 'nonce-N0NC3' https:\/\/x\.vscode-cdn\.net/);
    assert.doesNotMatch(csp, /unsafe-inline|unsafe-eval|\*/);
  });

  it("rewrites the bundle index.html: nonce on scripts, webview URIs, own CSP", () => {
    const html = buildStudioHtml(
      opts(
        '<html><head><meta http-equiv="Content-Security-Policy" content="default-src *">' +
          '<link rel="stylesheet" href="./studio.css"></head><body><div id="root"></div>' +
          '<script type="module" src="./studio.js"></script><script>alert(1)</script></body></html>',
      ),
    );
    assert.match(html, /href="https:\/\/x\.vscode-cdn\.net\/studio\/studio\.css"/);
    assert.match(html, /<script nonce="N0NC3" type="module" src="https:\/\/x\.vscode-cdn\.net\/studio\/studio\.js">/);
    assert.match(html, /<script nonce="N0NC3">alert\(1\)/);
    assert.equal((html.match(/Content-Security-Policy/g) ?? []).length, 1);
    assert.ok(html.indexOf("--installo-bg") > html.indexOf("studio.css"), "theme style must come after studio.css");
  });

  it("shows a placeholder that speaks the protocol when the bundle is missing", () => {
    const html = buildStudioHtml(opts(undefined));
    assert.match(html, /not part of this build/);
    assert.match(html, /type: "ready"/);
  });
});

describe("parseWebMessage", () => {
  it("accepts valid messages and rejects malformed ones", () => {
    assert.deepEqual(parseWebMessage({ type: "ready" }), { type: "ready" });
    assert.deepEqual(parseWebMessage({ type: "applyEdits", version: 3, edits: [{ offset: 1, length: 0, text: "a" }] }), {
      type: "applyEdits",
      version: 3,
      edits: [{ offset: 1, length: 0, text: "a" }],
    });
    assert.equal(parseWebMessage({ type: "applyEdits", version: 3, edits: [{ offset: "1", length: 0, text: "a" }] }), undefined);
    assert.equal(parseWebMessage({ type: "pickFiles", id: 1, kind: "nope" }), undefined);
    assert.equal(parseWebMessage({ type: "bogus" }), undefined);
    assert.equal(parseWebMessage(null), undefined);
  });
});
