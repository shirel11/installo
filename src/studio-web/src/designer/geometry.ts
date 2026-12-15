// Pure geometry of the designer: where on the replica a pointer would drop a block. The DOM is measured once into `Geometry`;
// everything below works on plain rectangles, so it is the same in any direction of writing and easy to test.
import { containers as modelContainers, locate, whyNot, type BlockNode, type Container, type Placement, type ScreenModel } from "../screens/experience/blocks";

export interface Rect {
  left: number;
  top: number;
  right: number;
  bottom: number;
}

export interface Geometry {
  /** Rectangle of every list that has an element on the replica, by `Container.key`. */
  containers: Map<string, Rect>;
  /** Where a pointer counts as "inside" a list: the list itself, widened to the whole body of its group or column so a drop below the last block still lands there. */
  hit: Map<string, Rect>;
  /** Rectangle of every block and part, by `BlockNode.key`. */
  blocks: Map<string, Rect>;
  /** The whole installer window. A drop anywhere on it (over fixed content such as the title, or on empty space) lands at the nearest place of the top level list. */
  window?: Rect;
}

export type WhyNot = NonNullable<ReturnType<typeof whyNot>>;

/** A gap in a list, with where to draw it. */
export interface Gap {
  container: Container;
  index: number;
  /** Horizontal line (when the list has blocks). */
  line?: { x1: number; x2: number; y: number };
  /** The empty list itself (when it has none). */
  zone?: Rect;
  /** A point that `findDrop` maps back to this gap. */
  point: { x: number; y: number };
}

export interface DropTarget extends Gap {
  /** Why the placement may not go here. */
  invalid?: WhyNot;
  /** The block would end up where it already is. */
  noop?: boolean;
}

/** Key of the list a block sits in: its key without the last segment. */
export const containerKeyOf = (blockKey: string): string => blockKey.slice(0, blockKey.lastIndexOf("."));

const inside = (r: Rect, x: number, y: number) => x >= r.left && x <= r.right && y >= r.top && y <= r.bottom;
const area = (r: Rect) => Math.max(0, r.right - r.left) * Math.max(0, r.bottom - r.top);

/** The gap `index` of `container`. Needs the container's rectangle; the blocks' rectangles give the line. */
export function gapAt(geo: Geometry, container: Container, index: number): Gap | undefined {
  const rect = geo.containers.get(container.key);
  if (!rect) return undefined;
  // A block without an element in the list (the fail screen's copy button sits in the footer) has no rectangle: the gaps use the neighbours that have one.
  const drawn = container.nodes.map((n, i) => ({ i, r: geo.blocks.get(n.key) })).filter((x): x is { i: number; r: Rect } => x.r !== undefined);
  const cx = (rect.left + rect.right) / 2;
  if (drawn.length === 0) return { container, index: container.nodes.length === 0 ? 0 : Math.min(index, container.nodes.length), zone: rect, point: { x: cx, y: (rect.top + rect.bottom) / 2 } };
  const before = [...drawn].reverse().find((x) => x.i < index);
  const after = drawn.find((x) => x.i >= index);
  let y: number;
  if (!before) y = after!.r.top - 4;
  else if (!after) y = before.r.bottom + 4;
  else y = (before.r.bottom + after.r.top) / 2;
  const cy = Math.min(rect.bottom - 1, Math.max(rect.top + 1, y));
  return { container, index, line: { x1: rect.left + 2, x2: rect.right - 2, y: cy }, point: { x: cx, y: cy } };
}

/** Where `placement` would land when dropped at (x, y): the deepest list under the point, and the gap in it nearest to the point. */
export function findDrop(model: ScreenModel, geo: Geometry, x: number, y: number, placement: Placement): DropTarget | null {
  const all = modelContainers(model);
  let best: Container | undefined;
  let bestArea = Infinity;
  for (const c of all) {
    const r = geo.hit.get(c.key) ?? geo.containers.get(c.key);
    if (!r || !inside(r, x, y)) continue;
    if (!best || c.depth > best.depth || (c.depth === best.depth && area(r) < bestArea)) {
      best = c;
      bestArea = area(r);
    }
  }
  if (!best && geo.window && inside(geo.window, x, y)) {
    // Over the window but not over a list (the header, the fixed content, the margins, the footer): the top level list takes it, at the place nearest to the pointer.
    best = all.find((c) => c.key === model.blocksPath.join("."));
  }
  if (!best) return null;
  let index = best.nodes.length;
  for (let i = 0; i < best.nodes.length; i++) {
    const r = geo.blocks.get(best.nodes[i]!.key);
    if (r && y < (r.top + r.bottom) / 2) {
      index = i;
      break;
    }
  }
  const gap = gapAt(geo, best, index);
  if (!gap) return null;
  const invalid = whyNot(model, placement, best);
  let noop = false;
  if (!invalid && placement.node) {
    const at = locate(model, placement.node);
    noop = at !== undefined && at.container.key === best.key && (index === at.index || index === at.index + 1);
  }
  return { ...gap, invalid, noop };
}

/** Every gap a keyboard drag can stop at, in reading order: the lists that accept the placement, with no no-op gaps. */
export function listGaps(model: ScreenModel, geo: Geometry, placement: Placement): Gap[] {
  const out: Gap[] = [];
  for (const c of modelContainers(model)) {
    if (whyNot(model, placement, c)) continue;
    const at = placement.node ? locate(model, placement.node) : undefined;
    for (let i = 0; i <= c.nodes.length; i++) {
      if (at && at.container.key === c.key && (i === at.index || i === at.index + 1)) continue;
      const g = gapAt(geo, c, i);
      if (g) out.push(g);
    }
  }
  // Reading order is top to bottom; lists side by side (columns) keep their model order for equal heights.
  return out
    .map((g, i) => ({ g, i }))
    .sort((a, b) => a.g.point.y - b.g.point.y || a.i - b.i)
    .map((x) => x.g);
}

/** The block a pointer is over: the innermost block whose rectangle holds the point. */
export function blockAt(geo: Geometry, x: number, y: number, nodes: BlockNode[]): BlockNode | undefined {
  let best: BlockNode | undefined;
  let bestArea = Infinity;
  for (const n of nodes) {
    const r = geo.blocks.get(n.key);
    if (r && inside(r, x, y) && area(r) <= bestArea) {
      best = n;
      bestArea = area(r);
    }
  }
  return best;
}

const toRect = (r: DOMRect): Rect => ({ left: r.left, top: r.top, right: r.right, bottom: r.bottom });

/**
 * Measures the replica inside `stage`. A screen that still has its built-in classic layout has no list element, so the area
 * under the header stands in for the top level list (the first edit writes the layout, see `blockEdits.ts`).
 */
export function measure(stage: HTMLElement, model: ScreenModel): Geometry {
  const geo: Geometry = { containers: new Map(), hit: new Map(), blocks: new Map() };
  stage.querySelectorAll<HTMLElement>("[data-drop-container]").forEach((el) => {
    const r = el.getBoundingClientRect();
    // An empty list is at least 40 px tall (CSS), so it can be hit; jsdom and detached trees report zero, which is kept as is.
    geo.containers.set(el.getAttribute("data-drop-container")!, toRect(r));
  });
  stage.querySelectorAll<HTMLElement>("[data-block-path]").forEach((el) => {
    geo.blocks.set(el.getAttribute("data-block-path")!, toRect(el.getBoundingClientRect()));
  });
  // The edge of a group or columns block stays with the list around it, so a block can still be put before or after it.
  for (const c of modelContainers(model)) {
    const own = c.owner ? geo.blocks.get(c.owner.key) : undefined;
    const list = geo.containers.get(c.key);
    if (!c.owner || !own || !list) continue;
    if (c.owner.kind === "group") geo.hit.set(c.key, { left: own.left + 1, right: own.right - 1, top: own.top + 8, bottom: own.bottom - 8 });
    else geo.hit.set(c.key, { left: list.left, right: list.right, top: own.top + 4, bottom: own.bottom - 4 });
  }
  const rootKey = model.blocksPath.join(".");
  const win = stage.querySelector<HTMLElement>("[data-replica-root]");
  if (win) {
    const r = win.getBoundingClientRect();
    if (r.width > 0 && r.height > 0) geo.window = toRect(r);
  }
  if (!geo.containers.has(rootKey)) {
    const root = win;
    if (root) {
      const r = root.getBoundingClientRect();
      const z = r.width / 640 || 1;
      geo.containers.set(rootKey, { left: r.left + 24 * z, right: r.right - 24 * z, top: r.top + (32 + 108) * z, bottom: r.top + (32 + 404) * z });
    }
  }
  return geo;
}
