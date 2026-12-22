import { beforeEach, describe, expect, it, vi } from "vitest";
import { applyEdits, diffLfToEdit, toLf } from "../../src/doc/yamlDoc";
import { HostClient } from "../../src/host/client";
import { DevHost } from "../../src/host/devHost";
import type { HostToWeb, WebToHost } from "../../src/host/protocol";
import { makeT } from "../../src/i18n";
import { applyQuickFix, fixesFor, type QuickFix } from "../../src/state/serverTools";
import { StudioStore } from "../../src/state/store";

const TEXT = "product:\n  name: A\n";
const init = (over: Partial<Extract<HostToWeb, { type: "init" }>> = {}): HostToWeb => ({ type: "init", text: TEXT, version: 1, uri: "file:///a.yaml", theme: { kind: "light", vars: {} }, locale: "en", readOnly: false, ...over });

function open() {
  const sent: WebToHost[] = [];
  let emit: (m: HostToWeb) => void = () => {};
  const store = new StudioStore(new HostClient({ send: (m) => sent.push(m), subscribe: (l) => ((emit = l), () => {}) }));
  store.start();
  emit(init());
  return { store, sent, emit: (m: HostToWeb) => emit(m) };
}
const tick = () => new Promise((r) => setTimeout(r, 0));

beforeEach(() => window.localStorage.clear());

describe("init for an open document", () => {
  it("keeps the screen when only the uri changed (Save As)", () => {
    const h = open();
    h.store.navigate("files");
    h.store.setViewMode("split");
    h.emit(init({ uri: "file:///b.yaml", version: 5 }));
    expect(h.store.getState()).toMatchObject({ uri: "file:///b.yaml", version: 5, screen: "files", viewMode: "split" });
  });

  it("starts over for another document", () => {
    const h = open();
    h.store.navigate("files");
    h.emit(init({ uri: "file:///b.yaml", text: "product:\n  name: B\n" }));
    expect(h.store.getState().screen).not.toBe("files");
  });
});

describe("flush before a save", () => {
  it("answers only after the host confirmed the edits", async () => {
    const h = open();
    h.store.edit((d) => d.set(["product", "name"], "New"));
    h.emit({ type: "flush", id: 7 });
    await tick();
    expect(h.sent.some((m) => m.type === "flushed")).toBe(false);
    h.emit({ type: "textChanged", text: "product:\n  name: New\n", version: 2 });
    h.emit({ type: "editsResult", version: 1, applied: true });
    await tick();
    expect(h.sent).toContainEqual({ type: "flushed", id: 7 });
  });

  it("answers at once when nothing waits", async () => {
    const h = open();
    h.emit({ type: "flush", id: 1 });
    await tick();
    expect(h.sent).toContainEqual({ type: "flushed", id: 1 });
  });
});

describe("cancelRpc", () => {
  it("is sent for a running request only, and the promise settles with the host's answer", async () => {
    const h = open();
    const abort = new AbortController();
    const p = h.store.client.rpc("installo/build", {}, abort.signal).catch((e: unknown) => e);
    const id = (h.sent.at(-1) as { id: number }).id;
    abort.abort();
    expect(h.sent.at(-1)).toEqual({ type: "cancelRpc", id });
    h.emit({ type: "rpcResult", id, error: { code: -32800, message: "Cancelled" } });
    expect(await p).toMatchObject({ code: -32800, cancelled: true });
  });

  it("stops a fake request of the dev host", async () => {
    const client = new HostClient(new DevHost({ fakeServer: true }));
    const progress = vi.fn();
    client.onMessage((m) => m.type === "notification" && m.method === "installo/progress" && progress());
    const abort = new AbortController();
    const p = client.rpc("installo/build", {}, abort.signal).catch((e: unknown) => e);
    abort.abort();
    expect(await p).toMatchObject({ code: -32800 });
    await new Promise((r) => setTimeout(r, 400));
    expect(progress).not.toHaveBeenCalled();
  });
});

describe("quick fixes and jumps", () => {
  const fix: QuickFix = { code: "X", title: "t", forText: TEXT, edits: [{ range: { start: { line: 1, character: 8 }, end: { line: 1, character: 9 } }, newText: "B" }] } as QuickFix;

  it("never applies a fix to another text than it was computed for", () => {
    const h = open();
    h.emit({ type: "textChanged", text: "# new\n" + TEXT, version: 2 });
    applyQuickFix(h.store, fix);
    expect(h.sent.some((m) => m.type === "applyEdits")).toBe(false);
    expect(h.store.getState().notice?.message).toBe(makeT("en")("fix.outdated"));
    expect(fixesFor([fix], { code: "X" } as never, "other")).toEqual([]);
    expect(fixesFor([fix], { code: "X" } as never, TEXT)).toHaveLength(1);
  });

  it("goes to the build results for a problem without a place", () => {
    const h = open();
    h.store.goToProblem({ id: "1", code: "INS5101", severity: "warning", message: "m" } as never);
    expect(h.store.getState().page).toBe("results");
    expect(h.store.getState().notice?.message).toBe(makeT("en")("problems.noPlace"));
  });

  it("shows text in the YAML view when the host has no text editor", () => {
    const h = open();
    h.store.revealText(3);
    expect(h.sent.at(-1)).toEqual({ type: "revealText", offset: 3 });
    h.emit({ type: "notification", method: "installo/hostState", params: { commands: ["save"], autoSave: false, recent: [] } });
    h.store.revealText(3);
    expect(h.store.getState()).toMatchObject({ viewMode: "yaml", yamlTarget: { offset: 3 } });
  });
});

describe("diffLfToEdit", () => {
  it.each([
    ["a\r\nb\r\nc", "a\nb\nX\nc"],
    ["a\r\nb\r\n", "a\n\nb\n"],
    ["a\r\n\r\nb", "a\nb"],
    ["x\u{1F600}y", "x\u{1F601}y"],
    ["a\nb", "a\nb"],
    ["", "a\n"],
    ["a\r\nb\nc", "a\nbb\nc"],
  ])("turns %j into %j and keeps the line ends", (before, after) => {
    const edits = diffLfToEdit(before, after);
    const result = applyEdits(before, edits);
    expect(toLf(result)).toBe(after);
    for (const e of edits) {
      expect(before.slice(e.offset - 1, e.offset + 1)).not.toBe("\r\n");
      expect(e.text).not.toMatch(/^[\uDC00-\uDFFF]|[\uD800-\uDBFF]$/);
    }
    if (before.includes("\r\n") && !/[^\r]\n/.test(before)) expect(result).not.toMatch(/[^\r]\n/);
  });
});
