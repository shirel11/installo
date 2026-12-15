import { describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { findDrop, gapAt, listGaps, type Geometry, type Rect } from "../../src/designer/geometry";
import { containers, flatten, readPageModel, type ScreenModel } from "../../src/screens/experience/blocks";
import { readPages } from "../../src/screens/experience/flow";

const model = (yaml: string): ScreenModel => readPageModel(readPages(new YamlDoc(yaml).toJS() as Record<string, unknown>)[0]!);

const R = (left: number, top: number, right: number, bottom: number): Rect => ({ left, top, right, bottom });

/**
 * A page of: text A (y 0-40), columns (y 50-150: two columns of 200 each), text B (y 160-200).
 * `rtl` puts column 0 on the right, as the browser does with dir="rtl".
 */
function layout(rtl: boolean): { m: ScreenModel; geo: Geometry } {
  const m = model(`pages:
  - id: p
    title: P
    blocks:
      - text: A
      - columns:
          - - text: L1
            - text: L2
          - []
      - text: B
`);
  const col0 = rtl ? R(400, 50, 600, 150) : R(0, 50, 200, 150);
  const col1 = rtl ? R(0, 50, 200, 150) : R(400, 50, 600, 150);
  const geo: Geometry = {
    containers: new Map([
      ["pages.0.blocks", R(0, 0, 600, 300)],
      ["pages.0.blocks.1.columns.0", col0],
      ["pages.0.blocks.1.columns.1", col1],
    ]),
    hit: new Map(),
    blocks: new Map([
      ["pages.0.blocks.0", R(0, 0, 600, 40)],
      ["pages.0.blocks.1", R(0, 50, 600, 150)],
      ["pages.0.blocks.1.columns.0.0", R(col0.left, 50, col0.right, 90)],
      ["pages.0.blocks.1.columns.0.1", R(col0.left, 100, col0.right, 140)],
      ["pages.0.blocks.2", R(0, 160, 600, 200)],
    ]),
  };
  return { m, geo };
}

describe("designer geometry: where a drop lands", () => {
  it("finds the gap between two siblings and draws the line halfway between them", () => {
    const { m, geo } = layout(false);
    const t = findDrop(m, geo, 300, 45, { kind: "text" })!;
    expect(t.container.key).toBe("pages.0.blocks");
    expect(t.index).toBe(1);
    expect(t.line?.y).toBe(45);
    // Above the first block and below the last one.
    expect(findDrop(m, geo, 300, 5, { kind: "text" })!.index).toBe(0);
    expect(findDrop(m, geo, 300, 250, { kind: "text" })!.index).toBe(3);
  });

  it("drops into the column under the pointer, in both directions of writing", () => {
    for (const rtl of [false, true]) {
      const { m, geo } = layout(rtl);
      // The point at x=500 is over column 1 in a left to right page and over column 0 in a right to left page.
      const t = findDrop(m, geo, 500, 120, { kind: "text" })!;
      expect(t.container.key).toBe(rtl ? "pages.0.blocks.1.columns.0" : "pages.0.blocks.1.columns.1");
      // Inside column 0's list the index follows the vertical position.
      const c0 = findDrop(m, geo, rtl ? 500 : 100, 95, { kind: "text" })!;
      expect(c0.container.key).toBe("pages.0.blocks.1.columns.0");
      expect(c0.index).toBe(1);
    }
  });

  it("shows an empty list as a zone and the gap of a non empty one as a line", () => {
    const { m, geo } = layout(false);
    const empty = findDrop(m, geo, 500, 100, { kind: "text" })!;
    expect(empty.zone).toEqual(R(400, 50, 600, 150));
    expect(empty.line).toBeUndefined();
    expect(findDrop(m, geo, 100, 95, { kind: "text" })!.line).toBeDefined();
  });

  it("marks a drop the rules refuse, with the reason", () => {
    const { m, geo } = layout(false);
    // Columns cannot go into columns.
    const t = findDrop(m, geo, 100, 95, { kind: "columns" })!;
    expect(t.invalid).toBe("columns");
    // A block cannot go into itself.
    const cols = flatten(m).find((n) => n.kind === "columns")!;
    expect(findDrop(m, geo, 100, 95, { kind: "columns", node: cols })!.invalid).toBe("columns");
  });

  it("calls a drop next to the block itself a no-op", () => {
    const { m, geo } = layout(false);
    const a = m.nodes[0]!;
    expect(findDrop(m, geo, 300, 45, { kind: "text", node: a })!.noop).toBe(true);
    expect(findDrop(m, geo, 300, 250, { kind: "text", node: a })!.noop).toBe(false);
  });

  it("finds nothing outside every list", () => {
    const { m, geo } = layout(false);
    expect(findDrop(m, geo, 900, 900, { kind: "text" })).toBeNull();
  });

  it("lists the gaps a keyboard drag can stop at in reading order, without the no-op ones and the refused lists", () => {
    const { m, geo } = layout(false);
    const gaps = listGaps(m, geo, { kind: "text", node: m.nodes[0]! });
    expect(gaps.map((g) => `${g.container.key}:${g.index}`)).toEqual([
      "pages.0.blocks.1.columns.0:0",
      "pages.0.blocks.1.columns.0:1",
      "pages.0.blocks.1.columns.1:0",
      "pages.0.blocks.1.columns.0:2",
      "pages.0.blocks:2",
      "pages.0.blocks:3",
    ]);
    expect(gaps.some((g) => g.container.key === "pages.0.blocks" && (g.index === 0 || g.index === 1))).toBe(false);
    // Every gap maps back to itself.
    for (const g of gaps) {
      const back = findDrop(m, geo, g.point.x, g.point.y, { kind: "text", node: m.nodes[0]! })!;
      expect(`${back.container.key}:${back.index}`).toBe(`${g.container.key}:${g.index}`);
    }
    const cols = containers(m).find((c) => c.key === "pages.0.blocks.1.columns.0")!;
    expect(gapAt(geo, cols, 1)?.line).toBeDefined();
    const noColumns = listGaps(m, geo, { kind: "columns" });
    expect(noColumns.every((g) => !g.container.owner)).toBe(true);
  });
});
