// Document edits of the screen editor. Every function returns a builder for `store.edit`; one user action is one composed edit,
// so one undo in the host takes it back. Only the touched nodes are rewritten, comments elsewhere stay.
import { composeEdits, type TextEdit, type YamlDoc } from "../../doc/yamlDoc";
import { HERO_PARTS, afterRemoval, defaultLayoutValue, legacyBlocks, locate, usedFieldIds, type BlockNode, type Drop, type Path, type ScreenModel } from "./blocks";

export type Builder = (doc: YamlDoc) => TextEdit[];
type Step = (doc: YamlDoc) => TextEdit[];

const same = (a: Path, b: Path) => a.length === b.length && a.every((s, i) => s === b[i]);

/** Steps that give the screen a written `blocks:` list: a custom page converts its fields and actions, a standard screen writes its default layout. */
export function materialize(model: ScreenModel): Step[] {
  // A welcome list that names no hero part: the four parts the native UI draws first are written in front of it.
  if (model.implicitHead) return HERO_PARTS.map((part, i): Step => (d) => d.insertItem(model.blocksPath, { part }, i));
  if (model.shape === "blocks") return [];
  if (model.shape === "legacy") {
    return [
      (d) => d.set(model.blocksPath, legacyBlocks(d.get(model.base) as Record<string, unknown>)),
      (d) => (d.has([...model.base, "fields"]) ? d.remove([...model.base, "fields"]) : []),
      (d) => (d.has([...model.base, "actions"]) ? d.remove([...model.base, "actions"]) : []),
    ];
  }
  const layout = defaultLayoutValue(model.screen as never);
  // The cancel screen has no default parts: `blocks:` appears with the first block that is added.
  return layout.length === 0 ? [] : [(d) => d.set(model.blocksPath, layout)];
}

/** Takes item `index` out of a list. A column that loses its only block becomes `[]` (a bare `-` would read as null). */
function dropItem(d: YamlDoc, container: Path, index: number): TextEdit[] {
  const list = d.get(container);
  if (typeof container[container.length - 1] === "number" && Array.isArray(list) && list.length === 1) return d.replace(container, []);
  return d.removeItem(container, index, false);
}

const run = (steps: Step[]): Builder => (d) => composeEdits(d.text, steps);

/** Index of a top-level legacy item inside `fields:` (`list: "fields"`) or `actions:`, when the gap is entirely inside one of them. */
function legacyList(model: ScreenModel, gap: number, count = 0): { list: "fields" | "actions"; at: number } | undefined {
  const f = model.legacyFields;
  if (gap + count <= f) return { list: "fields", at: gap };
  if (gap >= f) return { list: "actions", at: gap - f };
  return undefined;
}

/** Inserts a new block map at `drop`. A fields-only page stays as it is when the block is a field that lands among the fields. */
export function insertBlock(model: ScreenModel, value: Record<string, unknown>, drop: Drop): Builder {
  const topLevel = same(drop.container, model.blocksPath);
  if (model.shape === "legacy" && topLevel && "field" in value) {
    const spot = legacyList(model, drop.index);
    if (spot?.list === "fields") return (d) => d.insertItem([...model.base, "fields"], value.field, spot.at);
  }
  const steps = materialize(model);
  const empty = model.shape === "default" && model.nodes.length === 0;
  if (empty) return run([(d) => d.set(model.blocksPath, [value])]);
  steps.push((d) => d.insertItem(drop.container, value, drop.index));
  return run(steps);
}

/** Removes a block. The last block of a group takes the group with it; a column may become empty. */
export function removeBlock(model: ScreenModel, node: BlockNode): Builder {
  let target = node;
  // A group needs at least one block: removing its last child removes the group.
  for (;;) {
    const at = locate(model, target);
    if (at?.container.owner?.kind === "group" && at.container.nodes.length === 1) target = at.container.owner;
    else break;
  }
  const at = locate(model, target);
  if (!at) return () => [];
  const index = target.path[target.path.length - 1] as number;
  if (model.shape === "legacy" && same(at.container.path, model.blocksPath)) {
    const spot = legacyList(model, index, 1);
    // Removing the last field while actions remain would leave a page with no fields: convert first.
    if (spot && !(spot.list === "fields" && model.legacyFields === 1)) return (d) => d.removeItem([...model.base, spot.list], spot.at);
  }
  return run([...materialize(model), (d) => dropItem(d, at.container.path, index)]);
}

/** Moves a block to `drop` (a gap in any list of the screen). */
export function moveBlock(model: ScreenModel, node: BlockNode, drop: Drop): Builder {
  const at = locate(model, node);
  if (!at) return () => [];
  const from = node.path;
  const i = from[from.length - 1] as number;
  const sameList = same(at.container.path, drop.container);
  const to = sameList && drop.index > i ? drop.index - 1 : drop.index;
  if (sameList && to === i) return () => [];
  if (sameList) {
    if (model.shape === "legacy") {
      // A move inside the fields, or inside the actions, keeps the old shape.
      const f = model.legacyFields;
      const fromList = i < f ? "fields" : "actions";
      const base = fromList === "fields" ? 0 : f;
      const stays = fromList === "fields" ? to < f : to >= f;
      if (stays) return (d) => d.moveItem([...model.base, fromList], i - base, to - base);
    }
    return run([...materialize(model), (d) => d.moveItem(at.container.path, i, to)]);
  }
  let moved: unknown;
  const steps = materialize(model);
  steps.push((d) => {
    moved = d.get(from);
    // A column may end up empty, so nothing is pruned.
    return dropItem(d, at.container.path, i);
  });
  const target = afterRemoval(from, drop);
  steps.push((d) => d.insertItem(target.container, moved, target.index));
  return run(steps);
}

/** Removes `ui.screens.<name>`: layout, title, text and `hidden` go back to the built-in look. */
export function resetScreen(model: ScreenModel): Builder {
  return (d) => (d.has(model.base) ? d.remove(model.base) : []);
}

/** The path a block has after it was inserted at `drop`. */
export function insertedPath(drop: Drop): Path {
  return [...drop.container, drop.index];
}

/** The path a block has after it moved to `drop`. */
export function movedPath(from: Path, drop: Drop): Path {
  const t = afterRemoval(from, drop);
  const sameList = from.slice(0, -1).join(".") === drop.container.join(".");
  if (sameList) {
    const i = from[from.length - 1] as number;
    return [...drop.container, drop.index > i ? drop.index - 1 : drop.index];
  }
  return [...t.container, t.index];
}

/** A copy of a block map for "Duplicate": every field in it (also inside groups and columns) gets a new property name, since names are unique. */
export function duplicateValue(raw: Record<string, unknown>, project: Record<string, unknown>): Record<string, unknown> {
  const used = usedFieldIds(project);
  let n = 1;
  const fresh = () => {
    while (used.has(`FIELD_${n}`)) n++;
    used.add(`FIELD_${n}`);
    return `FIELD_${n}`;
  };
  const walk = (item: unknown) => {
    if (item === null || typeof item !== "object" || Array.isArray(item)) return;
    const o = item as Record<string, unknown>;
    const f = o.field;
    if (f !== null && typeof f === "object" && !Array.isArray(f)) (f as Record<string, unknown>).id = fresh();
    // A block id (the target of click rules) is unique within its screen: the copy has none until it gets rules of its own.
    else if ("id" in o) delete o.id;
    if (Array.isArray(o.blocks)) o.blocks.forEach(walk);
    if (Array.isArray(o.columns)) o.columns.forEach((c) => Array.isArray(c) && c.forEach(walk));
  };
  const copy = JSON.parse(JSON.stringify(raw)) as Record<string, unknown>;
  walk(copy);
  return copy;
}
