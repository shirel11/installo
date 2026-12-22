import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { applyEdits, diffToEdit } from "../../src/doc/yamlDoc";
import { HostClient } from "../../src/host/client";
import type { HostToWeb, WebToHost } from "../../src/host/protocol";
import { makeT } from "../../src/i18n";
import { StudioStore } from "../../src/state/store";

type Apply = Extract<WebToHost, { type: "applyEdits" }>;

/** A host under test control: it keeps the messages and answers `applyEdits` only when told to, with the version check of the real hosts. */
class ManualHost {
  version = 1;
  /** Texts before each applied edit: one undo step each. */
  readonly undo: string[] = [];
  readonly inbox: Apply[] = [];
  private listener: (m: HostToWeb) => void = () => {};
  readonly store: StudioStore;

  constructor(
    public text: string,
    private readonly refuse = false,
  ) {
    this.store = new StudioStore(new HostClient({ send: (m) => this.receive(m), subscribe: (l) => ((this.listener = l), () => {}) }));
    this.store.start();
  }

  private receive(m: WebToHost): void {
    if (m.type === "applyEdits") this.inbox.push(m);
    if (m.type === "ready") this.listener({ type: "init", text: this.text, version: this.version, uri: "file:///a.yaml", theme: { kind: "light", vars: {} }, locale: "en", readOnly: false });
  }

  /** Someone else changes the document. */
  external(text: string): void {
    this.text = text;
    this.version++;
    this.listener({ type: "textChanged", text, version: this.version });
  }

  /** Handles the oldest waiting `applyEdits`. */
  answer(): void {
    const m = this.inbox.shift()!;
    const applied = !this.refuse && m.version === this.version;
    if (applied) {
      this.undo.push(this.text);
      this.text = applyEdits(this.text, m.edits);
      this.version++;
    }
    this.listener({ type: "textChanged", text: this.text, version: this.version });
    this.listener({ type: "editsResult", version: m.version, applied });
  }
}

const NOT_APPLIED = makeT("en")("notice.editNotApplied");
const LIST = "files:\n  - a\n";
const add = (h: ManualHost, value: string) => h.store.edit((d) => d.insertItem(["files"], value));
const items = (h: ManualHost) => h.store.getState().doc.get(["files"]);
const notice = (h: ManualHost) => h.store.getState().notice?.message;

describe("edits until the host confirms them", () => {
  beforeEach(() => void vi.useFakeTimers());
  afterEach(() => void vi.useRealTimers());

  it("an accepted edit is sent once", () => {
    const h = new ManualHost(LIST);
    add(h, "b");
    h.answer();
    vi.advanceTimersByTime(60_000);
    expect(items(h)).toEqual(["a", "b"]);
    expect(h.store.getState().text).toBe(h.text);
    expect(h.inbox).toHaveLength(0);
    expect(h.undo).toHaveLength(1);
    expect(notice(h)).toBeUndefined();
  });

  it("a refused edit runs again on the new text, and the outside change stays", () => {
    const h = new ManualHost("x: 1\ny: 1\n");
    h.store.setField(["y"], 2);
    h.external("# note\nx: 5\ny: 1\n");
    expect(h.inbox).toHaveLength(1);
    h.answer();
    h.answer();
    expect(h.text).toBe("# note\nx: 5\ny: 2\n");
    expect(h.undo).toHaveLength(1);
    expect(notice(h)).toBeUndefined();
  });

  it("an edit the host always refuses ends with a notice, and the next edit is still tried", () => {
    const h = new ManualHost(LIST, true);
    add(h, "b");
    for (let i = 0; i < 3; i++) h.answer();
    expect(h.inbox).toHaveLength(0);
    expect(notice(h)).toBe(NOT_APPLIED);
    expect(h.text).toBe(LIST);
    add(h, "c");
    expect(h.inbox).toHaveLength(1);
  });

  it("a host that never answers ends with a notice after three attempts", () => {
    const h = new ManualHost(LIST);
    add(h, "b");
    vi.advanceTimersByTime(8_999);
    expect(h.inbox).toHaveLength(3);
    expect(notice(h)).toBeUndefined();
    vi.advanceTimersByTime(1);
    expect(h.inbox).toHaveLength(3);
    expect(notice(h)).toBe(NOT_APPLIED);
  });

  it("a slow host that answers after the timer applies the edit once, also with another edit waiting", () => {
    const h = new ManualHost(LIST);
    add(h, "b");
    add(h, "c");
    vi.advanceTimersByTime(3_000);
    expect(h.inbox).toHaveLength(2); // the edit and its copy, both for version 1
    h.answer(); // applies "b"; "c" goes out for version 2
    h.answer(); // refuses the copy: this answer must not touch "c"
    expect(h.inbox.map((m) => m.version)).toEqual([2]);
    h.answer();
    vi.advanceTimersByTime(60_000);
    expect(items(h)).toEqual(["a", "b", "c"]);
    expect(h.undo).toHaveLength(2);
    expect(h.inbox).toHaveLength(0);
    expect(notice(h)).toBeUndefined();
  });

  it("late answers for refused copies do not use up the attempts of the edit in flight", () => {
    const h = new ManualHost(LIST);
    add(h, "b");
    vi.advanceTimersByTime(3_000);
    h.external("# note\n" + LIST);
    h.answer(); // refused: attempt 3 goes out for version 2
    h.answer(); // the refused copy of version 1 is ignored
    expect(h.inbox.map((m) => m.version)).toEqual([2]);
    h.answer();
    expect(items(h)).toEqual(["a", "b"]);
    expect(notice(h)).toBeUndefined();
  });

  it("late answers to an abandoned edit are not taken for the next edit of the same version", () => {
    const h = new ManualHost(LIST);
    add(h, "b");
    vi.advanceTimersByTime(9_000);
    expect(notice(h)).toBe(NOT_APPLIED);
    add(h, "c");
    expect(h.inbox.map((m) => m.version)).toEqual([1, 1, 1, 1]);
    while (h.inbox.length > 0) h.answer(); // the first copy of "b" is applied, everything else for version 1 is refused
    expect(items(h)).toEqual(["a", "b", "c"]);
    expect(h.undo).toHaveLength(2);
  });

  it("two queued edits keep their order when the first is refused", () => {
    const h = new ManualHost(LIST);
    add(h, "b");
    add(h, "c");
    h.external("files:\n  - z\n");
    h.answer();
    h.answer();
    h.answer();
    expect(items(h)).toEqual(["z", "b", "c"]);
    expect(h.undo).toHaveLength(2);
  });

  it("a retry that can no longer be made says why", () => {
    const h = new ManualHost("x: 1\n");
    h.store.setField(["x"], 2);
    h.external('x: "open\n');
    h.answer();
    expect(notice(h)).toBe(makeT("en")("notice.syntaxBlocksEdit"));
    expect(h.inbox).toHaveLength(0);
  });

  it("a whole-text undo never erases an outside change", () => {
    const h = new ManualHost("x: 2\n");
    h.store.edit((d) => diffToEdit(d.text, "x: 1\n"));
    h.external("x: 2\ny: 3\n");
    h.answer();
    expect(h.text).toBe("x: 2\ny: 3\n");
    expect(h.inbox).toHaveLength(0);
    expect(notice(h)).toBe(NOT_APPLIED);
  });
});
