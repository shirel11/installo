// The appearance model: which keys apply to which block, ranges, and the colors.
import { describe, expect, it } from "vitest";
import { appearanceCount, applicableTo, defaultSize, readAppearance, rawAppearance } from "../../src/screens/experience/appearance";
import { newBlockValue, whyKindNot, type PaletteItem } from "../../src/screens/experience/blocks";

const keys = (kind: Parameters<typeof applicableTo>[0]["kind"], part?: never) => {
  const a = applicableTo({ kind, part })!;
  return [...a.text, ...a.box, ...a.layout];
};

describe("appearance model", () => {
  it("follows the table of the contract", () => {
    expect(keys("text")).toEqual(expect.arrayContaining(["size", "weight", "italic", "underline", "color", "background", "border", "borderWidth", "radius", "padding", "align", "width", "spaceBefore", "spaceAfter"]));
    expect(keys("button")).not.toContain("padding");
    expect(keys("field")).toEqual(["size", "weight", "italic", "underline", "color", "width", "spaceBefore", "spaceAfter"]);
    expect(keys("image")).toEqual(["border", "borderWidth", "radius", "align", "spaceBefore", "spaceAfter"]);
    expect(keys("group")).not.toContain("align");
    expect(keys("columns")).toEqual(["spaceBefore", "spaceAfter"]);
    expect(keys("divider")).toEqual(["color", "spaceBefore", "spaceAfter"]);
    expect(keys("part", "title" as never)).toContain("align");
    expect(keys("part", "folderPicker" as never)).toEqual(["spaceBefore", "spaceAfter"]);
    expect(applicableTo({ kind: "action", part: undefined })).toBeUndefined();
  });

  it("reads well formed values only and counts what is written", () => {
    const raw = { size: 99, weight: "bold", italic: true, color: "#ff0000", background: "pink", width: 50, radius: 8, align: "middle" };
    expect(readAppearance(raw)).toEqual({ weight: "bold", italic: true, color: "#ff0000", width: 50, radius: 8 });
    expect(readAppearance({ color: "accent", border: "danger" })).toEqual({ color: "accent", border: "danger" });
    expect(appearanceCount({ kind: "field", raw: { field: { id: "A", appearance: { size: 9 } } } })).toBe(1);
    expect(rawAppearance({ kind: "text", raw: { text: "x" } })).toEqual({});
  });

  it("shows the default size in points", () => {
    expect(defaultSize({ kind: "text", raw: { text: "x" }, part: undefined })).toBe(10.5);
    expect(defaultSize({ kind: "text", raw: { text: "x", style: "heading" }, part: undefined })).toBe(13.5);
    expect(defaultSize({ kind: "text", raw: { text: "x", style: "note" }, part: undefined })).toBe(9);
  });
});

describe("new blocks", () => {
  const item = (id: string, kind: PaletteItem["kind"], more: Partial<PaletteItem> = {}): PaletteItem => ({ id, kind, simple: true, ...more });
  const text = { text: "T", field: "F", heading: "H", link: "L", action: "A", button: "Help", callout: "Note", item: "Item" };
  it("writes the YAML of the contract", () => {
    expect(newBlockValue(item("b", "button"), text, "FIELD_1", "button-3")).toEqual({ button: "Help", id: "button-3" });
    expect(newBlockValue(item("d", "divider"), text, "FIELD_1")).toEqual({ divider: true });
    expect(newBlockValue(item("c", "callout"), text, "FIELD_1")).toEqual({ callout: "Note" });
    expect(newBlockValue(item("l", "list"), text, "FIELD_1")).toEqual({ list: ["Item", "Item"] });
    expect(newBlockValue(item("m", "field", { fieldType: "multiline" }), text, "FIELD_1")).toEqual({ field: { id: "FIELD_1", label: "F", type: "multiline" } });
  });
  it("keeps buttons off the progress screen", () => {
    expect(whyKindNot("progress", "button")).toBe("button");
    expect(whyKindNot("finish", "button")).toBeUndefined();
    expect(whyKindNot("progress", "list")).toBeUndefined();
  });
});
