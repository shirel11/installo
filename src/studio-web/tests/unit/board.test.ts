import { describe, expect, it } from "vitest";
import { applyEdits, composeEdits, YamlDoc } from "../../src/doc/yamlDoc";
import { addBranch, canConnect, connectGoto, insertPage, removeGoto } from "../../src/screens/experience/boardEdits";
import { buildBoard, complementary, gotoValueOf, keyOfScreen, type BoardScreen } from "../../src/screens/experience/board";
import { readPages } from "../../src/screens/experience/flow";

const HEAD = `product:
  name: A
  manufacturer: M
  version: 1.0.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
files: [a/]
`;
const rawOf = (yaml: string) => new YamlDoc(HEAD + yaml).toJS() as Record<string, unknown>;

/** The screens as the Experience screen lists them: the install chain with `pages` custom pages, then the other screens. */
function screens(pages: number, extra: Partial<Record<string, Partial<BoardScreen>>> = {}): BoardScreen[] {
  const keys = ["welcome", "license", "folder", ...Array.from({ length: pages }, (_, i) => `custom:${i}`), "ready", "progress", "finish"];
  const list: BoardScreen[] = keys.map((key) => ({ key, group: "install", ...(key.startsWith("custom:") ? { page: Number(key.slice(7)) } : {}), ...extra[key] }));
  return [...list, ...["maint", "fail", "cancel"].map((key): BoardScreen => ({ key, group: "other" }))];
}
const pairs = (b: ReturnType<typeof buildBoard>, kind: string) => b.edges.filter((e) => e.kind === kind).map((e) => `${e.from}>${e.to}${e.label ? `:${e.label}` : ""}`);

describe("flow board model", () => {
  it("lays the default flow out as one row with Next arrows, the results of the install and the maintenance screen", () => {
    const b = buildBoard(rawOf(""), screens(0), "install");
    expect(pairs(b, "next")).toEqual(["welcome>license", "license>folder", "folder>ready", "ready>progress", "progress>finish"]);
    expect(pairs(b, "result")).toEqual(["progress>finish:ok", "progress>fail:fail", "progress>cancel:cancel"]);
    expect(pairs(b, "repair")).toEqual(["maint>progress"]);
    expect(b.cells.welcome).toEqual({ col: 0, row: 0 });
    expect(b.cells.finish).toEqual({ col: 5, row: 0 });
    expect(b.cells.fail).toEqual({ col: 5, row: 1 });
    expect(b.cells.cancel).toEqual({ col: 5, row: 2 });
    expect(b.cells.maint).toEqual({ col: 3, row: 2 });
    // No license text: the license screen is not shown, so Next goes around it.
    expect(pairs(b, "skip")).toEqual(["welcome>folder"]);
  });

  it("draws an arrow around a page with a condition and around a whole run of hidden or off screens", () => {
    const yaml = `product:
  name: A
  manufacturer: M
  version: 1.0.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
  license: eula.rtf
files: [a/]
pages:
  - { id: a, title: A, when: USE_SQL }
  - { id: b, title: B }
`;
    const raw = new YamlDoc(yaml).toJS() as Record<string, unknown>;
    const b = buildBoard(raw, screens(2), "install");
    expect(pairs(b, "skip")).toEqual(["folder>custom:1"]);
    expect(b.edges.find((e) => e.kind === "skip")?.when).toBe("USE_SQL");
    const off = buildBoard(raw, screens(2, { "custom:0": { off: "Install only" }, "custom:1": { hidden: true } }), "upgrade");
    expect(pairs(off, "skip")).toEqual(["folder>ready"]);
  });

  it("puts two pages with opposite conditions side by side as a branch, with yes and no arrows and no skip", () => {
    const raw = rawOf(`pages:
  - { id: sql, title: SQL, when: USE_SQL = "1" }
  - { id: local, title: Local, when: NOT (USE_SQL = "1") }
  - { id: last, title: Last }
`);
    const b = buildBoard(raw, screens(3), "install");
    expect(b.cells["custom:0"]).toEqual({ col: 3, row: 0 });
    expect(b.cells["custom:1"]).toEqual({ col: 3, row: 1 });
    expect(b.cells["custom:2"]).toEqual({ col: 4, row: 0 });
    expect(b.branches["custom:0"]).toEqual({ group: "custom:0", side: "yes", condition: 'USE_SQL = "1"' });
    expect(b.branches["custom:1"]).toMatchObject({ group: "custom:0", side: "no" });
    expect(pairs(b, "next")).toEqual(expect.arrayContaining(["folder>custom:0:yes", "folder>custom:1:no", "custom:0>custom:2", "custom:1>custom:2"]));
    expect(pairs(b, "skip")).toEqual(["welcome>folder"]);
  });

  it("reads jumps from rules and from footer buttons, with where they are written", () => {
    const raw = rawOf(`pages:
  - id: opts
    title: Options
    blocks:
      - link: Advanced
        id: adv
    actions:
      - { on: click, target: adv, goto: extra }
      - { on: next, when: SKIP, goto: ready }
    buttons:
      - { button: back }
      - { button: next }
      - { id: help, text: Help, action: { goto: welcome } }
  - { id: extra, title: Extra }
`);
    const b = buildBoard(raw, screens(2), "install");
    const gotos = b.edges.filter((e) => e.kind === "goto");
    expect(gotos.map((e) => `${e.from}>${e.to}:${e.label}`)).toEqual(["custom:0>custom:1:click", "custom:0>ready:next", "custom:0>welcome:button"]);
    expect(gotos[0]).toMatchObject({ source: "rule", element: "adv", path: ["pages", 0, "actions", 0] });
    expect(gotos[1]).toMatchObject({ when: "SKIP", path: ["pages", 0, "actions", 1] });
    expect(gotos[2]).toMatchObject({ source: "button", element: "help", path: ["pages", 0, "buttons", 2] });
    expect(b.actions["custom:0"]).toHaveLength(2);
  });

  it("hangs each check on the screen whose Next runs it: general checks by on (ready by default) and the checks of a field on its page", () => {
    const raw = rawOf(`pages:
  - id: toolkit
    title: Toolkit
    blocks:
      - field: { id: TOOLKIT_PATH, label: Toolkit, type: path, checks: [ { contains: [ 'bin\\\\x.exe' ], message: M } ] }
checks:
  - { value: "[INSTALLDIR]", freeSpaceMb: 100, message: Space. }
  - { value: "[TOOLKIT_PATH]", on: toolkit, folderExists: true, message: Folder. }
`);
    const b = buildBoard(raw, screens(1), "install");
    expect(b.checks.ready!.map((c) => c.item.kind)).toEqual(["freeSpaceMb"]);
    expect(b.checks["custom:0"]!.map((c) => c.item.kind)).toEqual(["folderExists", "contains"]);
    expect(b.checks["custom:0"]![1]).toMatchObject({ listPath: ["pages", 0, "blocks", 0, "field", "checks"], field: { id: "TOOLKIT_PATH" } });
  });

  it("puts steps and scripts on the install-time lane by stage, dimmed when they do not run in the view", () => {
    const raw = rawOf(`steps:
  - { id: stop, at: beforeFiles, on: [install, upgrade], closeApp: A.exe }
  - { id: copy, copy: "[X]", to: "[INSTALLDIR]" }
  - { id: last, at: end, run: bin\\\\a.cmd }
  - { id: bye, on: uninstall, run: bin\\\\b.cmd }
scripts:
  - { run: setup.ps1, when: [install, upgrade] }
  - { run: undo.ps1, when: uninstall }
`);
    const install = buildBoard(raw, screens(0), "install").work;
    expect(install.beforeFiles.map((w) => w.step?.id)).toEqual(["stop"]);
    expect(install.afterFiles.map((w) => w.step?.id)).toEqual(["copy"]);
    expect(install.end.map((w) => w.step?.id ?? w.run)).toEqual(["last", "setup.ps1"]);
    expect(install.uninstall.map((w) => w.step?.id ?? w.run)).toEqual(["bye", "undo.ps1"]);
    expect(install.files).toEqual([]);
    const upgrade = buildBoard(raw, screens(0), "upgrade").work;
    expect(upgrade.afterFiles[0]!.runs).toBe(false);
    expect(upgrade.end.map((w) => w.runs)).toEqual([false, true]);
    expect(upgrade.end[1]).toMatchObject({ kind: "script", path: ["scripts", 0], phases: ["install", "upgrade"] });
  });

  it("knows opposite conditions and maps screen names to keys and back", () => {
    expect(complementary("A", "NOT A")).toBe(true);
    expect(complementary('A = "1"', 'not  (A = "1")')).toBe(true);
    expect(complementary("A", "NOT B")).toBe(false);
    expect(complementary("", "NOT ")).toBe(false);
    const pages = readPages(rawOf("pages:\n  - { id: one, title: One }\n  - { title: No id }\n"));
    expect(keyOfScreen("one", pages)).toBe("custom:0");
    expect(keyOfScreen("features", pages)).toBe("features");
    expect(keyOfScreen("finish", pages)).toBeUndefined();
    expect(gotoValueOf("custom:0", pages)).toBe("one");
    expect(gotoValueOf("custom:1", pages)).toBeUndefined();
    expect(gotoValueOf("progress", pages)).toBeUndefined();
  });
});

describe("flow board edits", () => {
  const apply = (yaml: string, make: (raw: Record<string, unknown>) => ((d: YamlDoc) => import("../../src/doc/yamlDoc").TextEdit[]) | undefined) => {
    const doc = new YamlDoc(HEAD + yaml);
    const b = make(doc.toJS() as Record<string, unknown>);
    if (!b) return undefined;
    return new YamlDoc(applyEdits(doc.text, b(doc))).toJS() as Record<string, any>;
  };

  it("draws a jump as a Next rule, refuses what the installer cannot do, and removes it again", () => {
    const pages = "pages:\n  - { id: a, title: A }\n  - { id: b, title: B }\n";
    const out = apply(pages, (raw) => connectGoto(raw, "custom:0", "ready"))!;
    expect(out.pages[0].actions).toEqual([{ on: "next", goto: "ready" }]);
    const std = apply(pages, (raw) => connectGoto(raw, "welcome", "custom:1"))!;
    expect(std.ui.screens.welcome.actions).toEqual([{ on: "next", goto: "b" }]);
    const raw = rawOf(pages);
    expect(canConnect(raw, "custom:0", "custom:0")).toBe("self");
    expect(canConnect(raw, "finish", "welcome")).toBe("noGoto");
    expect(canConnect(raw, "progress", "welcome")).toBe("noGoto");
    expect(canConnect(raw, "custom:0", "finish")).toBe("noTarget");
    expect(connectGoto(raw, "custom:0", "finish")).toBeUndefined();
    const back = apply(`pages:\n  - { id: a, title: A, blocks: [ { text: x } ], actions: [ { on: next, goto: ready } ], buttons: [ { button: next }, { id: h, text: H, action: { goto: welcome } } ] }\n`, (r) => {
      const edges = buildBoard(r, screens(1), "install").edges.filter((e) => e.kind === "goto");
      return (d) => composeEdits(d.text, edges.map((e) => removeGoto(r, e)!).reverse());
    })!;
    expect(back.pages[0].actions).toBeUndefined();
    expect(back.pages[0].buttons).toEqual([{ button: "next" }]);
  });

  it("adds a page at a place and a branch as two pages with opposite conditions", () => {
    const seed = { title: "New", text: "Hello" };
    const out = apply("pages:\n  - { id: page1, title: A }\n", (raw) => insertPage(raw, 0, seed))!;
    expect(out.pages.map((p: any) => p.id)).toEqual(["page2", "page1"]);
    const first = apply("", (raw) => insertPage(raw, 5, seed))!;
    expect(first.pages).toEqual([{ id: "page1", title: "New", blocks: [{ text: "Hello" }] }]);
    const br = apply("pages:\n  - { id: page1, title: A }\n  - { id: z, title: Z }\n", (raw) => addBranch(raw, 0, 'USE_SQL = "1"', seed))!;
    expect(br.pages.map((p: any) => [p.id, p.when])).toEqual([["page1", 'USE_SQL = "1"'], ["page3", 'NOT (USE_SQL = "1")'], ["z", undefined]]);
    const board = buildBoard(new YamlDoc(HEAD + "pages:\n" + br.pages.map((p: any) => `  - ${JSON.stringify(p)}\n`).join("")).toJS() as Record<string, unknown>, screens(3), "install");
    expect(board.branches["custom:1"]?.side).toBe("no");
    expect(addBranch(rawOf("pages:\n  - { id: a }\n"), 0, "  ", seed)).toBeUndefined();
  });
});
