import { describe, expect, it } from "vitest";
import { validateProject } from "../../src/schema/validate";
import { applyEdits, YamlDoc } from "../../src/doc/yamlDoc";
import { insertBlock, moveBlock, removeBlock, resetScreen } from "../../src/screens/experience/blockEdits";
import {
  SCREEN_PARTS,
  allowsActions,
  allowsFields,
  containers,
  findNode,
  freeParts,
  isRequiredPart,
  kindOf,
  nextFieldId,
  paletteFor,
  readPageModel,
  readScreenModel,
  stepTarget,
  usedFieldIds,
  whyNot,
  type ScreenModel,
} from "../../src/screens/experience/blocks";
import { readPages } from "../../src/screens/experience/flow";

const BASE = `product:
  name: A
  manufacturer: M
  version: 1.0.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
files: [a/]
`;

const BLOCKS_PAGE = `${BASE}pages:
  - id: database
    title: Database
    blocks:
      - text: Hello [ProductName]
      - columns:
          - - field: { id: DB_SERVER, label: Server }
          - - field: { id: DB_PORT, label: Port, type: port }
      - group: Sign in
        blocks:
          - field: { id: DB_USER, label: User }
          - field: { id: DB_PASS, label: Password, type: password }
      - spacer: small
`;

const LEGACY_PAGE = `${BASE}# keep me
pages:
  - id: p1
    title: One
    fields:
      - id: A_ONE
        label: One
      - id: A_TWO
        label: Two # trailing
    actions:
      - label: Test
        run: test-port
`;

const page = (text: string, i = 0): ScreenModel => readPageModel(readPages(new YamlDoc(text).toJS() as Record<string, unknown>)[i]!);
const screen = (text: string, name: Parameters<typeof readScreenModel>[1]) => readScreenModel(new YamlDoc(text).toJS() as Record<string, unknown>, name);
const apply = (text: string, b: (d: YamlDoc) => ReturnType<typeof insertBlock> extends (d: YamlDoc) => infer R ? R : never) => applyEdits(text, b(new YamlDoc(text)));
const result = (text: string, build: ReturnType<typeof insertBlock>) => apply(text, build);
const valid = (text: string) => validateProject(new YamlDoc(text).toJS());
const keys = (m: ScreenModel) => containers(m).flatMap((c) => c.nodes.map((n) => n.key));

describe("block read model", () => {
  it("finds the kind of a block map", () => {
    expect(kindOf({ text: "x" })).toBe("text");
    expect(kindOf({ part: "summary" })).toBe("part");
    expect(kindOf({})).toBeUndefined();
    expect(kindOf("x")).toBeUndefined();
  });

  it("reads a page with nested blocks and gives every block its path", () => {
    const m = page(BLOCKS_PAGE);
    expect(m.shape).toBe("blocks");
    expect(m.nodes.map((n) => n.kind)).toEqual(["text", "columns", "group", "spacer"]);
    expect(m.nodes[1]!.columns.map((c) => c.length)).toEqual([1, 1]);
    expect(m.nodes[1]!.columns[1]![0]!.path).toEqual(["pages", 0, "blocks", 1, "columns", 1, 0]);
    expect(m.nodes[1]!.columns[1]![0]!.dataPath).toEqual(["pages", 0, "blocks", 1, "columns", 1, 0, "field"]);
    expect(m.nodes[2]!.children[1]!.field).toMatchObject({ id: "DB_PASS", type: "password" });
    expect(m.nodes[2]!.summary).toBe("Sign in");
    expect(containers(m).map((c) => c.depth)).toEqual([0, 1, 1, 1]);
  });

  it("shows fields and actions of an old page as blocks that already have their future paths", () => {
    const m = page(LEGACY_PAGE);
    expect(m.shape).toBe("legacy");
    expect(m.legacyFields).toBe(2);
    expect(m.nodes.map((n) => [n.kind, n.key])).toEqual([
      ["field", "pages.0.blocks.0"],
      ["field", "pages.0.blocks.1"],
      ["action", "pages.0.blocks.2"],
    ]);
    expect(m.nodes[1]!.dataPath).toEqual(["pages", 0, "fields", 1]);
    expect(m.nodes[2]!.dataPath).toEqual(["pages", 0, "actions", 0]);
  });

  it("reads the default layout of a standard screen, and the written one when there is one", () => {
    const d = screen(BASE, "folder");
    expect(d.shape).toBe("default");
    expect(d.customized).toBe(false);
    expect(d.nodes.map((n) => n.part)).toEqual(["folderPicker"]);
    expect(d.nodes.every((n) => n.virtual && n.dataPath === undefined)).toBe(true);

    const w = screen(`${BASE}ui:\n  screens:\n    folder:\n      title: Where\n      hidden: true\n      blocks:\n        - part: folderPicker\n        - text: Hi\n`, "folder");
    expect(w.shape).toBe("blocks");
    expect(w).toMatchObject({ customized: true, title: "Where", hidden: true });
    expect(w.nodes.map((n) => n.kind)).toEqual(["part", "text"]);
    expect(w.nodes[0]!.dataPath).toEqual(["ui", "screens", "folder", "blocks", 0]);
  });
});

describe("screen rules", () => {
  it("has the default layout, required and optional parts of the table in docs/ui-blocks.md", () => {
    expect(SCREEN_PARTS.progress).toEqual({ required: ["progressBar"], optional: ["progressStatus"], defaultLayout: ["progressStatus", "progressBar"] });
    expect(SCREEN_PARTS.license.required).toEqual(["licenseText", "licenseAccept"]);
    expect(SCREEN_PARTS.cancel.defaultLayout).toEqual([]);
    // the built-in folder screen draws no free-space line
    expect(SCREEN_PARTS.folder).toEqual({ required: ["folderPicker"], optional: ["diskSpace"], defaultLayout: ["folderPicker"] });
    expect(SCREEN_PARTS.finish.optional).toEqual(["resultMessage", "launchApp"]);
  });

  it("allows fields on every screen but progress, and actions only on welcome, license, folder, ready and custom pages", () => {
    expect(["welcome", "license", "folder", "ready", "maint", "finish", "fail", "cancel", "custom"].every((s) => allowsFields(s as never))).toBe(true);
    expect(allowsFields("progress")).toBe(false);
    expect(["welcome", "license", "folder", "ready", "custom"].every((s) => allowsActions(s as never))).toBe(true);
    expect(["progress", "finish", "maint", "fail", "cancel"].some((s) => allowsActions(s as never))).toBe(false);
  });

  it("marks required parts and lists the parts not used yet", () => {
    const m = screen(`${BASE}ui:\n  screens:\n    folder:\n      blocks:\n        - part: folderPicker\n`, "folder");
    expect(isRequiredPart(m, m.nodes[0]!)).toBe(true);
    expect(freeParts(m)).toEqual(["diskSpace"]);
    expect(freeParts(page(BLOCKS_PAGE))).toEqual([]);
  });

  it("offers the short palette in simple mode and everything the screen allows in advanced mode", () => {
    const m = screen(BASE, "welcome");
    expect(paletteFor(m, false).map((p) => p.id)).toEqual(["text", "heading", "field-text", "field-checkbox", "field-choice", "image", "action", "block-button", "callout", "list", "divider", "group", "columns", "spacer"]);
    expect(paletteFor(m, true).map((p) => p.id)).toEqual(["text", "heading", "field-text", "field-checkbox", "field-choice", "image", "action", "block-button", "callout", "list", "divider", "group", "columns", "spacer", "link", "field-path", "field-password", "field-multiline", "columns-3"]);
    // A part appears once it is free: after the layout drops it.
    const noNotice = screen(`${BASE}ui:\n  screens:\n    welcome:\n      blocks:\n        - text: Hi\n`, "welcome");
    expect(paletteFor(noNotice, true).at(-1)?.id).toBe("part-upgradeNotice");
    // The tools stay on a screen that refuses them, disabled with the reason: no inputs and no test buttons on progress, inputs but no test buttons on finish.
    const disabled = (name: "progress" | "finish") => Object.fromEntries(paletteFor(screen(BASE, name), true).filter((p) => p.disabled).map((p) => [p.id, p.disabled]));
    expect(disabled("progress")).toEqual({ "field-text": "field", "field-checkbox": "field", "field-choice": "field", action: "action", "block-button": "button", "field-path": "field", "field-password": "field", "field-multiline": "field" });
    expect(disabled("finish")).toEqual({ action: "action" });
    expect(paletteFor(screen(BASE, "welcome"), true).some((p) => p.disabled)).toBe(false);
  });

  it("refuses placements the parser would refuse", () => {
    const m = page(BLOCKS_PAGE);
    const [top, col0, col1, grp] = containers(m);
    expect(whyNot(m, { kind: "text" }, top!)).toBeUndefined();
    expect(whyNot(m, { kind: "columns" }, col0!)).toBe("columns");
    expect(whyNot(m, { kind: "columns" }, grp!)).toBeUndefined();
    expect(whyNot(m, { kind: "part", part: "summary" }, top!)).toBe("part");
    // A block cannot go into itself.
    expect(whyNot(m, { kind: "group", node: m.nodes[2]!, part: undefined }, grp!)).toBe("self");
    // The last child of a group cannot leave it.
    const g = readPageModel(readPages(new YamlDoc(`${BASE}pages:\n  - id: p\n    title: t\n    blocks:\n      - group: G\n        blocks:\n          - text: only\n      - text: other\n`).toJS() as Record<string, unknown>)[0]!);
    expect(whyNot(g, { kind: "text", node: g.nodes[0]!.children[0]! }, containers(g)[0]!)).toBe("lastChild");
    expect(col1).toBeDefined();
    const s = screen(BASE, "progress");
    expect(whyNot(s, { kind: "field" }, containers(s)[0]!)).toBe("field");
    expect(whyNot(s, { kind: "action" }, containers(s)[0]!)).toBe("action");
    // Inputs fit the finish screen, test buttons do not.
    const fin = screen(BASE, "finish");
    expect(whyNot(fin, { kind: "field" }, containers(fin)[0]!)).toBeUndefined();
    expect(whyNot(fin, { kind: "action" }, containers(fin)[0]!)).toBe("action");
    expect(whyNot(s, { kind: "part", part: "progressBar" }, containers(s)[0]!)).toBe("part");
  });

  it("limits nesting to four levels", () => {
    const m = page(`${BASE}pages:\n  - id: p\n    title: t\n    blocks:\n      - group: a\n        blocks:\n          - group: b\n            blocks:\n              - group: c\n                blocks:\n                  - text: deep\n`);
    const deepest = containers(m).at(-1)!;
    expect(deepest.depth).toBe(3);
    expect(whyNot(m, { kind: "text" }, deepest)).toBeUndefined();
    expect(whyNot(m, { kind: "group" }, deepest)).toBe("depth");
  });

  it("finds the next free property name across pages, blocks and standard screens", () => {
    const raw = new YamlDoc(`${BLOCKS_PAGE}ui:\n  screens:\n    welcome:\n      blocks:\n        - field: { id: FIELD_1 }\n`).toJS() as Record<string, unknown>;
    expect([...usedFieldIds(raw)].sort()).toEqual(["DB_PASS", "DB_PORT", "DB_SERVER", "DB_USER", "FIELD_1"]);
    expect(nextFieldId(raw)).toBe("FIELD_2");
  });

  it("steps one place, into a neighbouring group or columns, and out at the edges", () => {
    const m = page(BLOCKS_PAGE);
    const text = m.nodes[0]!;
    // Down from the text: the next block is columns, so it enters its first column.
    expect(stepTarget(m, text, 1)).toEqual({ container: ["pages", 0, "blocks", 1, "columns", 0], index: 0 });
    // The spacer going up enters the group at its end.
    expect(stepTarget(m, m.nodes[3]!, -1)).toEqual({ container: ["pages", 0, "blocks", 2, "blocks"], index: 2 });
    // The first child of the group going up leaves it, before the group.
    expect(stepTarget(m, m.nodes[2]!.children[0]!, -1)).toEqual({ container: ["pages", 0, "blocks"], index: 2 });
    // At the very top there is nowhere to go.
    const first = page(`${BASE}pages:\n  - id: p\n    title: t\n    blocks:\n      - text: a\n      - text: b\n`);
    expect(stepTarget(first, first.nodes[0]!, -1)).toBeUndefined();
    expect(stepTarget(first, first.nodes[0]!, 1)).toEqual({ container: ["pages", 0, "blocks"], index: 2 });
  });
});

describe("block edits", () => {
  it("inserts at a position and keeps the result valid", () => {
    const m = page(BLOCKS_PAGE);
    const out = result(BLOCKS_PAGE, insertBlock(m, { text: "New" }, { container: m.blocksPath, index: 1 }));
    expect(page(out).nodes.map((n) => n.summary)).toEqual(["Hello [ProductName]", "New", "2", "Sign in", "small"]);
    expect(valid(out)).toEqual([]);
  });

  it("keeps a fields-only page in the old shape when a field is added among the fields", () => {
    const m = page(LEGACY_PAGE);
    const out = result(LEGACY_PAGE, insertBlock(m, { field: { id: "A_NEW", label: "New", type: "text" } }, { container: m.blocksPath, index: 1 }));
    expect(out).not.toContain("blocks:");
    expect(out).toContain("# keep me");
    expect(out).toContain("# trailing");
    expect(readPages(new YamlDoc(out).toJS() as Record<string, unknown>)[0]!.fields.map((f) => f.id)).toEqual(["A_ONE", "A_NEW", "A_TWO"]);
  });

  it("converts a fields page to blocks in one edit when a non-field block is added", () => {
    const m = page(LEGACY_PAGE);
    const edits = (() => {
      const d = new YamlDoc(LEGACY_PAGE);
      return insertBlock(m, { text: "Intro" }, { container: m.blocksPath, index: 0 })(d);
    })();
    const out = applyEdits(LEGACY_PAGE, edits);
    const after = page(out);
    expect(after.shape).toBe("blocks");
    expect(after.nodes.map((n) => n.kind)).toEqual(["text", "field", "field", "action"]);
    expect(out).not.toMatch(/^\s+fields:/m);
    expect(out).not.toMatch(/^\s+actions:/m);
    expect(out).toContain("# keep me");
    expect(valid(out)).toEqual([]);
  });

  it("moves a block inside a list, and into a group", () => {
    const m = page(BLOCKS_PAGE);
    const up = result(BLOCKS_PAGE, moveBlock(m, m.nodes[3]!, { container: m.blocksPath, index: 0 }));
    expect(page(up).nodes.map((n) => n.kind)).toEqual(["spacer", "text", "columns", "group"]);

    const into = result(BLOCKS_PAGE, moveBlock(m, m.nodes[0]!, { container: ["pages", 0, "blocks", 2, "blocks"], index: 1 }));
    const a = page(into);
    expect(a.nodes.map((n) => n.kind)).toEqual(["columns", "group", "spacer"]);
    expect(a.nodes[1]!.children.map((n) => n.kind)).toEqual(["field", "text", "field"]);
    expect(valid(into)).toEqual([]);
  });

  it("rewrites the target path when the moved block sits before the target list", () => {
    const m = page(BLOCKS_PAGE);
    // Spacer (index 3) into the second column: indices before it do not shift. Text (index 0) into the group (index 2 becomes 1).
    const out = result(BLOCKS_PAGE, moveBlock(m, m.nodes[0]!, { container: ["pages", 0, "blocks", 1, "columns", 1], index: 1 }));
    const a = page(out);
    expect(a.nodes.map((n) => n.kind)).toEqual(["columns", "group", "spacer"]);
    expect(a.nodes[0]!.columns[1]!.map((n) => n.kind)).toEqual(["field", "text"]);
  });

  it("leaves a column empty instead of dropping it when its last block moves out", () => {
    const m = page(BLOCKS_PAGE);
    const out = result(BLOCKS_PAGE, moveBlock(m, m.nodes[1]!.columns[0]![0]!, { container: m.blocksPath, index: 0 }));
    const a = page(out);
    expect(a.nodes[2]!.columns.map((c) => c.length)).toEqual([0, 1]);
    expect(a.nodes[2]!.kind).toBe("columns");
    expect(valid(out)).toEqual([]);
  });

  it("removes a block, and the group together with its last child", () => {
    const m = page(BLOCKS_PAGE);
    expect(page(result(BLOCKS_PAGE, removeBlock(m, m.nodes[0]!))).nodes.map((n) => n.kind)).toEqual(["columns", "group", "spacer"]);
    const once = result(BLOCKS_PAGE, removeBlock(m, m.nodes[2]!.children[0]!));
    const m2 = page(once);
    expect(m2.nodes[2]!.children).toHaveLength(1);
    const twice = result(once, removeBlock(m2, m2.nodes[2]!.children[0]!));
    expect(page(twice).nodes.map((n) => n.kind)).toEqual(["text", "columns", "spacer"]);
    expect(valid(twice)).toEqual([]);
  });

  it("removes a field from an old page without converting it", () => {
    const m = page(LEGACY_PAGE);
    const out = result(LEGACY_PAGE, removeBlock(m, m.nodes[0]!));
    expect(out).not.toContain("blocks:");
    expect(page(out).nodes.map((n) => n.kind)).toEqual(["field", "action"]);
  });

  it("writes the default layout of a standard screen before the first structural edit", () => {
    const m = screen(BASE, "folder");
    const out = result(BASE, insertBlock(m, { text: "Pick a folder" }, { container: m.blocksPath, index: 0 }));
    const a = screen(out, "folder");
    expect(a.shape).toBe("blocks");
    expect(a.nodes.map((n) => n.kind)).toEqual(["text", "part"]);
    expect(a.nodes.map((n) => n.part)).toEqual([undefined, "folderPicker"]);
    expect(valid(out)).toEqual([]);
  });

  it("starts the layout of the cancel screen with the new block", () => {
    const m = screen(BASE, "cancel");
    const out = result(BASE, insertBlock(m, { text: "Bye" }, { container: m.blocksPath, index: 0 }));
    expect(screen(out, "cancel").nodes.map((n) => n.summary)).toEqual(["Bye"]);
    expect(valid(out)).toEqual([]);
  });

  it("reset removes ui.screens.<name> and keeps the other screens", () => {
    const text = `${BASE}ui:\n  style: modern\n  screens:\n    welcome:\n      title: Hi\n    folder:\n      hidden: true\n`;
    const out = result(text, resetScreen(screen(text, "welcome")));
    expect(out).not.toContain("welcome");
    expect(out).toContain("folder:");
    expect(out).toContain("style: modern");
    const last = result(out, resetScreen(screen(out, "folder")));
    expect(last).not.toContain("screens");
    expect(valid(last)).toEqual([]);
  });

  it("finds a node by its key", () => {
    const m = page(BLOCKS_PAGE);
    expect(findNode(m, "pages.0.blocks.2.blocks.1")?.field?.id).toBe("DB_PASS");
    expect(keys(m)).toContain("pages.0.blocks.1.columns.0.0");
  });
});

describe("the welcome hero is part of the flow", () => {
  const W = (blocks: string) => `${BASE}ui:\n  screens:\n    welcome:\n      blocks:\n${blocks}`;

  it("has the four hero parts first in the default layout", () => {
    const m = screen(BASE, "welcome");
    expect(m.implicitHead).toBe(false);
    expect(m.nodes.map((n) => n.part)).toEqual(["logo", "title", "subtitle", "hint", "upgradeNotice"]);
    expect(SCREEN_PARTS.welcome.optional).toEqual(["logo", "title", "subtitle", "hint", "upgradeNotice"]);
    expect(m.nodes.every((n) => n.virtual)).toBe(true);
  });

  it("gives a list that names none of them the four first, and shifts the paths of the written blocks by four", () => {
    const m = screen(W("        - text: One\n        - group: G\n          blocks:\n            - text: Inner\n"), "welcome");
    expect(m.implicitHead).toBe(true);
    expect(m.nodes.map((n) => n.part ?? n.kind)).toEqual(["logo", "title", "subtitle", "hint", "text", "group"]);
    expect(m.nodes.slice(0, 4).every((n) => n.virtual && n.dataPath === undefined)).toBe(true);
    // The path is where the block is once the parts are written; the data is where it is now.
    expect(m.nodes[4]!.key).toBe("ui.screens.welcome.blocks.4");
    expect(m.nodes[4]!.dataPath).toEqual(["ui", "screens", "welcome", "blocks", 0]);
    expect(m.nodes[5]!.children[0]!.key).toBe("ui.screens.welcome.blocks.5.blocks.0");
    expect(m.nodes[5]!.children[0]!.dataPath).toEqual(["ui", "screens", "welcome", "blocks", 1, "blocks", 0]);
    expect(freeParts(m)).toEqual(["upgradeNotice"]);
  });

  it("does not add the four to a list that names one of them, also inside a group", () => {
    const some = screen(W("        - part: title\n        - text: One\n"), "welcome");
    expect(some.implicitHead).toBe(false);
    expect(some.nodes.map((n) => n.part ?? n.kind)).toEqual(["title", "text"]);
    expect(freeParts(some)).toEqual(["logo", "subtitle", "hint", "upgradeNotice"]);
    expect(screen(W("        - group: G\n          blocks:\n            - part: hint\n"), "welcome").implicitHead).toBe(false);
  });

  it("writes the parts in front of the list when a block is dropped between them, with the right index", () => {
    const text = W("        - text: One\n");
    const m = screen(text, "welcome");
    // Between the title (1) and the subtitle (2) of the implicit hero.
    const out = result(text, insertBlock(m, { field: { id: "OPT", label: "Option", type: "checkbox" } }, { container: m.blocksPath, index: 2 }));
    const list = new YamlDoc(out).get(["ui", "screens", "welcome", "blocks"]) as Record<string, unknown>[];
    expect(list.map((b) => b.part ?? Object.keys(b)[0])).toEqual(["logo", "title", "field", "subtitle", "hint", "text"]);
    expect(valid(out)).toEqual([]);
    const after = screen(out, "welcome");
    expect(after.implicitHead).toBe(false);
    expect(after.nodes.map((n) => n.part ?? n.kind)).toEqual(["logo", "title", "field", "subtitle", "hint", "text"]);
  });

  it("moves a written block above the hero, and a hero part below a block", () => {
    const text = W("        - text: One\n        - text: Two\n");
    const m = screen(text, "welcome");
    const up = result(text, moveBlock(m, m.nodes[5]!, { container: m.blocksPath, index: 0 }));
    expect((new YamlDoc(up).get(["ui", "screens", "welcome", "blocks"]) as Record<string, unknown>[]).map((b) => b.part ?? b.text)).toEqual(["Two", "logo", "title", "subtitle", "hint", "One"]);
    const down = result(text, moveBlock(m, m.nodes[0]!, { container: m.blocksPath, index: 5 }));
    expect((new YamlDoc(down).get(["ui", "screens", "welcome", "blocks"]) as Record<string, unknown>[]).map((b) => b.part ?? b.text)).toEqual(["title", "subtitle", "hint", "One", "logo", "Two"]);
    expect(valid(up)).toEqual([]);
    expect(valid(down)).toEqual([]);
  });

  it("removes a hero part from the default layout and from the implicit one", () => {
    const m = screen(BASE, "welcome");
    const out = result(BASE, removeBlock(m, m.nodes[0]!));
    expect((new YamlDoc(out).get(["ui", "screens", "welcome", "blocks"]) as { part: string }[]).map((b) => b.part)).toEqual(["title", "subtitle", "hint", "upgradeNotice"]);
    const text = W("        - text: One\n");
    const w = screen(text, "welcome");
    const gone = result(text, removeBlock(w, w.nodes[3]!));
    expect((new YamlDoc(gone).get(["ui", "screens", "welcome", "blocks"]) as Record<string, unknown>[]).map((b) => b.part ?? b.text)).toEqual(["logo", "title", "subtitle", "One"]);
  });

  it("offers a removed hero part in the simple palette, and the hero parts are not allowed on other screens", () => {
    const m = screen(W("        - part: title\n"), "welcome");
    const items = paletteFor(m, false).filter((p) => p.kind === "part");
    expect(items.map((p) => p.part)).toEqual(["logo", "subtitle", "hint"]);
    const f = screen(BASE, "finish");
    expect(whyNot(f, { kind: "part", part: "logo" }, containers(f)[0]!)).toBe("part");
    expect(whyNot(m, { kind: "part", part: "logo" }, containers(m)[0]!)).toBeUndefined();
    // A hero part may not be used twice.
    expect(whyNot(m, { kind: "part", part: "title" }, containers(m)[0]!)).toBe("part");
  });
});
