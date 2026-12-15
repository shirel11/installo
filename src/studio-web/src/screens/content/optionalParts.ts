// Read model and YAML edits for `features`, shown to the user as "Optional parts".
import type { TextEdit } from "../../host/protocol";
import { composeEdits, type PathSegment, type YamlDoc } from "../../doc/yamlDoc";
import { isObj, text } from "../system/parts";

export const MAX_DEPTH = 4;

export interface PartNode {
  id: string;
  title: string;
  description: string;
  default: boolean;
  required: boolean;
  hidden: boolean;
  /** Path of the part in the document, for example ["features", 1, "features", 0]. */
  path: PathSegment[];
  /** 0 for a top level part. */
  depth: number;
  parentId: string | undefined;
  children: PartNode[];
}

function readList(v: unknown, base: PathSegment[], depth: number, parentId: string | undefined): PartNode[] {
  return (Array.isArray(v) ? v : []).filter(isObj).map((o, i) => {
    const path: PathSegment[] = [...base, i];
    const id = text(o.id);
    return {
      id,
      title: text(o.title),
      description: text(o.description),
      default: typeof o.default === "boolean" ? o.default : true,
      required: o.required === true,
      hidden: o.hidden === true,
      path,
      depth,
      parentId,
      children: readList(o.features, [...path, "features"], depth + 1, id),
    };
  });
}

/** The top level parts (with their children). The first one is the main part. */
export const readParts = (raw: Record<string, unknown>): PartNode[] => readList(raw.features, ["features"], 0, undefined);

/** Parts in reading order. */
export function flattenParts(nodes: readonly PartNode[]): PartNode[] {
  return nodes.flatMap((n) => [n, ...flattenParts(n.children)]);
}

export const partName = (p: PartNode): string => p.title || p.id;

export interface Usage {
  files: number;
  shortcuts: number;
  other: number;
}

/** A place that names a part: `key[index].feature`. */
export interface Reference {
  key: string;
  index: number;
  id: string;
}

/** Every top level list item that has a `feature` key. */
export function referencesOf(raw: Record<string, unknown>): Reference[] {
  const out: Reference[] = [];
  for (const [key, v] of Object.entries(raw)) {
    if (key === "features" || !Array.isArray(v)) continue;
    v.forEach((item, index) => {
      if (isObj(item) && typeof item.feature === "string" && item.feature !== "") out.push({ key, index, id: item.feature });
    });
  }
  return out;
}

/** How many file rules, shortcuts and other items each part owns (its own, children not included). */
export function usageByPart(raw: Record<string, unknown>): Map<string, Usage> {
  const m = new Map<string, Usage>();
  for (const r of referencesOf(raw)) {
    const u = m.get(r.id) ?? { files: 0, shortcuts: 0, other: 0 };
    if (r.key === "files") u.files++;
    else if (r.key === "shortcuts") u.shortcuts++;
    else u.other++;
    m.set(r.id, u);
  }
  return m;
}

export const usageTotal = (u: Usage | undefined): number => (u ? u.files + u.shortcuts + u.other : 0);

/** A free MSI identifier made from a name. */
export function makeId(name: string, taken: ReadonlySet<string>): string {
  let base = name.replace(/[^A-Za-z0-9_.]+/g, "").slice(0, 60);
  if (!/^[A-Za-z_]/.test(base)) base = `Part${base}`;
  let id = base;
  for (let n = 2; taken.has(id); n++) id = `${base}${n}`;
  return id;
}

export const allIds = (parts: readonly PartNode[]): Set<string> => new Set(flattenParts(parts).map((p) => p.id));

const MAIN_TITLE = "Main program";

/** Adds a part: at the top level (creating the main part first when there are none) or inside `parent`. */
export function addPart(d: YamlDoc, parts: readonly PartNode[], title: string, parent?: PartNode): TextEdit[] {
  const taken = allIds(parts);
  const mainId = makeId("Main", taken);
  if (!parent && parts.length === 0) {
    taken.add(mainId);
    return d.set(["features"], [{ id: mainId, title: MAIN_TITLE, required: true }, { id: makeId(title, taken), title, default: false }]);
  }
  const item = { id: makeId(title, taken), title, default: false };
  return d.insertItem(parent ? [...parent.path, "features"] : ["features"], item);
}

const sameList = (a: readonly PathSegment[], b: readonly PathSegment[]) => a.length === b.length && a.every((s, i) => s === b[i]);
const listOf = (p: PartNode): PathSegment[] => p.path.slice(0, -1);
const indexOf = (p: PartNode): number => p.path[p.path.length - 1] as number;

/** The deepest nesting below a part (0 when it has no children). */
const height = (p: PartNode): number => (p.children.length === 0 ? 0 : 1 + Math.max(...p.children.map(height)));

/** The sibling above, if any. */
function previousSibling(all: readonly PartNode[], p: PartNode): PartNode | undefined {
  return flattenParts(all).find((x) => sameList(listOf(x), listOf(p)) && indexOf(x) === indexOf(p) - 1);
}

export const canIndent = (all: readonly PartNode[], p: PartNode): boolean => {
  const prev = previousSibling(all, p);
  return !!prev && prev.depth + 1 + height(p) < MAX_DEPTH;
};
/** The first top level part is the main part and stays first. */
export const canOutdent = (p: PartNode): boolean => p.depth > 0;

function relocate(d: YamlDoc, p: PartNode, target: PathSegment[], index?: number): TextEdit[] {
  const value = d.get(p.path);
  return composeEdits(d.text, [(x) => x.remove(p.path), (x) => x.insertItem(target, value, index)]);
}

/** Makes the part a child of the sibling above it. */
export function indentPart(d: YamlDoc, all: readonly PartNode[], p: PartNode): TextEdit[] {
  const prev = previousSibling(all, p);
  return prev ? relocate(d, p, [...prev.path, "features"]) : [];
}

/** Moves the part out of its parent, right after it. */
export function outdentPart(d: YamlDoc, all: readonly PartNode[], p: PartNode): TextEdit[] {
  const parent = flattenParts(all).find((x) => x.id === p.parentId && sameList([...x.path, "features"], listOf(p)));
  return parent ? relocate(d, p, listOf(parent), indexOf(parent) + 1) : [];
}

/** The part that gets the content of a deleted part: its parent, else the main part. */
export function fallbackPart(all: readonly PartNode[], p: PartNode): PartNode | undefined {
  if (p.parentId) return flattenParts(all).find((x) => x.id === p.parentId);
  return all.find((x) => x !== p);
}

/** Deletes a part and its children. Everything that named one of them moves to `into` (the main part means: no `feature` key). */
export function deletePart(d: YamlDoc, all: readonly PartNode[], p: PartNode, into: PartNode | undefined): TextEdit[] {
  const gone = new Set(flattenParts([p]).map((x) => x.id));
  const mainId = all[0]?.id;
  const refs = referencesOf(d.toJS() as Record<string, unknown>).filter((r) => gone.has(r.id));
  const steps: Array<(x: YamlDoc) => TextEdit[]> = refs.map((r) => (x) => {
    const path: PathSegment[] = [r.key, r.index, "feature"];
    return !into || into.id === mainId ? x.remove(path, false) : x.set(path, into.id);
  });
  steps.push((x) => x.remove(p.path));
  return composeEdits(d.text, steps);
}
