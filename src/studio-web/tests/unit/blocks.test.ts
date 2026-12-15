import { describe, expect, it } from "vitest";
import { validateProject } from "../../src/schema/validate";
import { applyEdits, YamlDoc } from "../../src/doc/yamlDoc";
import { insertBlock, moveBlock, removeBlock, resetScreen } from "../../src/screens/experience/blockEdits";
import {
  SCREEN_PARTS,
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

  it("allows fields and actions only on welcome, license, folder, ready and custom pages", () => {
    expect(["welcome", "license", "folder", "ready", "custom"].every((s) => allowsFields(s as never))).toBe(true);
    expect(["progress", "finish", "maint", "fail", "cancel"].some((s) => allowsFields(s as never))).toBe(false);
  });

  it("marks required parts and lists the parts not used yet", () => {
    const m = screen(`${BASE}ui:\n  screens:\n    folder:\n      blocks:\n        - part: folderPicker\n`, "folder");
    expect(isRequiredPart(m, m.nodes[0]!)).toBe(true);
    expect(freeParts(m)).toEqual(["diskSpace"]);
    expect(freeParts(page(BLOCKS_PAGE))).toEqual([]);
  });

  it("offers the short palette in simple mode and everything the screen allows in advanced mode", () => {
    const m = screen(BASE, "welcome");
    expect(paletteFor(m, false).map((p) => p.id)).toEqual(["text", "heading", "field-text", "field-checkbox", "field-choice", "image", "action", "group", "columns", "spacer"]);
    expect(paletteFor(m, true).map((p) => p.id)).toEqual(["text", "heading", "field-text", "field-checkbox", "field-choice", "image", "action", "group", "columns", "spacer", "link", "field-path", "field-password", "columns-3"]);
    // A part appears once it is free: after the layout drops it.
    const noNotice = screen(`${BASE}ui:\n  screens:\n    welcome:\n      blocks:\n        - text: Hi\n`, "welcome");
    expect(paletteFor(noNotice, true).at(-1)?.id).toBe("part-upgradeNotice");
    // No fields or actions on the progress screen.
    expect(paletteFor(screen(BASE, "progress"), true).map((p) => p.id)).toEqual(["text", "heading", "image", "group", "columns", "spacer", "link", "columns-3"]);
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
