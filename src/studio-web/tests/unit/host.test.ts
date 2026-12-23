import { describe, expect, it, vi } from "vitest";
import { HostClient, RpcFailure } from "../../src/host/client";
import { DevHost, applyTextEdits } from "../../src/host/devHost";
import { vscodeTransport, webView2Transport } from "../../src/host/webview";
import type { HostToWeb } from "../../src/host/protocol";

const tick = () => new Promise((r) => setTimeout(r, 0));

describe("DevHost and HostClient", () => {
  it("answers ready with init, then keeps text in memory", async () => {
    const client = new HostClient(new DevHost({ text: "a: 1\n", locale: "he" }));
    const got: HostToWeb[] = [];
    client.onMessage((m) => got.push(m));
    client.ready();
    await tick();
    expect(got[0]).toMatchObject({ type: "init", text: "a: 1\n", version: 1, locale: "he", readOnly: false });
    client.applyEdits(1, [{ offset: 3, length: 1, text: "2" }]);
    await tick();
    expect(got[1]).toMatchObject({ type: "textChanged", text: "a: 2\n", version: 2 });
    expect(got[2]).toEqual({ type: "editsResult", version: 1, applied: true });
  });
  it("ignores edits for a stale version and answers with the current text", async () => {
    const client = new HostClient(new DevHost({ text: "a: 1\n" }));
    const got: HostToWeb[] = [];
    client.onMessage((m) => got.push(m));
    client.ready();
    client.applyEdits(99, [{ offset: 0, length: 1, text: "z" }]);
    await tick();
    expect(got.slice(-2)).toMatchObject([{ type: "textChanged", text: "a: 1\n", version: 1 }, { type: "editsResult", version: 99, applied: false }]);
  });
  it("answers every rpc with -32601, which the client reports as unavailable", async () => {
    const client = new HostClient(new DevHost());
    const e = await client.rpc("installo/model").catch((x: unknown) => x);
    expect(e).toBeInstanceOf(RpcFailure);
    expect((e as RpcFailure).code).toBe(-32601);
    expect((e as RpcFailure).unavailable).toBe(true);
  });
  it("pickFiles resolves with a list of paths", async () => {
    const client = new HostClient(new DevHost());
    expect((await client.pickFiles("folder", true)).length).toBeGreaterThan(0);
  });
  it("applyTextEdits applies edits that refer to the same text", () => {
    expect(applyTextEdits("abcdef", [{ offset: 0, length: 1, text: "X" }, { offset: 4, length: 2, text: "" }])).toBe("Xbcd");
  });
  it("matches rpc results by id and rejects on error", async () => {
    const sent: unknown[] = [];
    let listener: (m: HostToWeb) => void = () => {};
    const client = new HostClient({ send: (m) => sent.push(m), subscribe: (l) => ((listener = l), () => {}) });
    const p = client.rpc("x", { a: 1 });
    const id = (sent[0] as { id: number }).id;
    listener({ type: "rpcResult", id, result: { ok: 1 } });
    await expect(p).resolves.toEqual({ ok: 1 });
    const q = client.rpc("y");
    listener({ type: "rpcResult", id: (sent[1] as { id: number }).id, error: { code: -32010, message: "no", data: { reason: "x" } } });
    await expect(q).rejects.toMatchObject({ code: -32010, message: "no" });
  });
});

describe("webview transports", () => {
  it("VS Code: posts through acquireVsCodeApi and receives window messages", () => {
    const post = vi.fn();
    const handlers: Array<(e: MessageEvent) => void> = [];
    const w = { acquireVsCodeApi: () => ({ postMessage: post }), addEventListener: (_: string, f: (e: MessageEvent) => void) => handlers.push(f), removeEventListener: vi.fn() } as unknown as Window;
    const t = vscodeTransport(w)!;
    t.send({ type: "ready" });
    expect(post).toHaveBeenCalledWith({ type: "ready" });
    const seen: HostToWeb[] = [];
    t.subscribe((m) => seen.push(m));
    handlers[0]!({ data: { type: "theme", theme: { kind: "dark", vars: {} } } } as MessageEvent);
    handlers[0]!({ data: "noise" } as MessageEvent);
    expect(seen).toHaveLength(1);
  });
  it("is undefined outside a webview", () => {
    expect(vscodeTransport({} as Window)).toBeUndefined();
    expect(webView2Transport({} as Window)).toBeUndefined();
  });
  it("WebView2: accepts objects and JSON strings", () => {
    const post = vi.fn();
    const handlers: Array<(e: MessageEvent) => void> = [];
    const w = { chrome: { webview: { postMessage: post, addEventListener: (_: string, f: (e: MessageEvent) => void) => handlers.push(f), removeEventListener: vi.fn() } } } as unknown as Window;
    const t = webView2Transport(w)!;
    const seen: HostToWeb[] = [];
    t.subscribe((m) => seen.push(m));
    handlers[0]!({ data: JSON.stringify({ type: "textChanged", text: "", version: 2 }) } as MessageEvent);
    handlers[0]!({ data: { type: "textChanged", text: "", version: 3 } } as MessageEvent);
    expect(seen.map((m) => (m as { version: number }).version)).toEqual([2, 3]);
  });
});
