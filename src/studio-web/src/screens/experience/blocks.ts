// Pure read model of the screen blocks of docs/ui-blocks.md: what a screen holds, what it may hold, and where a block may go.
import { str } from "../../doc/model";
import { readButtons, type ButtonItem } from "./buttons";
import { readField, type BuiltIn, type CustomPage, type PageFieldModel } from "./flow";

export type Path = (string | number)[];

export type BlockKind = "text" | "field" | "image" | "link" | "action" | "group" | "columns" | "spacer" | "part" | "button" | "divider" | "callout" | "list";

/** Kind keys in the order the reader tests them. A block map has exactly one. */
export const BLOCK_KINDS: readonly BlockKind[] = ["text", "field", "image", "link", "action", "group", "columns", "spacer", "part", "button", "divider", "callout", "list"];

export type PartName =
  | "logo"
  | "title"
  | "subtitle"
  | "hint"
  | "upgradeNotice"
  | "licenseText"
  | "licenseAccept"
  | "folderPicker"
  | "diskSpace"
  | "summary"
  | "progressBar"
  | "progressStatus"
  | "resultMessage"
  | "launchApp"
  | "maintenanceOptions"
  | "errorDetails"
  | "logLink";

export const PART_NAMES: readonly PartName[] = [
  "logo",
  "title",
  "subtitle",
  "hint",
  "upgradeNotice",
  "licenseText",
  "licenseAccept",
  "folderPicker",
  "diskSpace",
  "summary",
  "progressBar",
  "progressStatus",
  "resultMessage",
  "launchApp",
  "maintenanceOptions",
  "errorDetails",
  "logLink",
];

/** The four lines of the welcome hero, in their built-in order. They are parts of the flow of `welcome` only (docs/ui-blocks.md, "The layout rule"). */
export const HERO_PARTS: readonly PartName[] = ["logo", "title", "subtitle", "hint"];
export const isHeroPart = (p: PartName | undefined): boolean => p !== undefined && HERO_PARTS.includes(p);

export interface ScreenParts {
  required: readonly PartName[];
  optional: readonly PartName[];
  /** Layout used while `ui.screens.<name>.blocks` is absent. */
  defaultLayout: readonly PartName[];
}

/** The table "Standard screens" of docs/ui-blocks.md. */
export const SCREEN_PARTS: Record<BuiltIn, ScreenParts> = {
  welcome: { required: [], optional: [...HERO_PARTS, "upgradeNotice"], defaultLayout: [...HERO_PARTS, "upgradeNotice"] },
  license: { required: ["licenseText", "licenseAccept"], optional: [], defaultLayout: ["licenseText", "licenseAccept"] },
  folder: { required: ["folderPicker"], optional: ["diskSpace"], defaultLayout: ["folderPicker"] },
  ready: { required: [], optional: ["summary"], defaultLayout: ["summary"] },
  progress: { required: ["progressBar"], optional: ["progressStatus"], defaultLayout: ["progressStatus", "progressBar"] },
  finish: { required: [], optional: ["resultMessage", "launchApp"], defaultLayout: ["resultMessage", "launchApp"] },
  maint: { required: ["maintenanceOptions"], optional: [], defaultLayout: ["maintenanceOptions"] },
  fail: { required: [], optional: ["errorDetails", "logLink"], defaultLayout: ["errorDetails", "logLink"] },
  cancel: { required: [], optional: [], defaultLayout: [] },
};

/** Screens that `hidden` applies to. */
export const HIDEABLE: readonly BuiltIn[] = ["welcome", "folder", "ready"];

/** Where `field` blocks (input, checkbox, choice, path, password) are allowed: every screen but `progress` (INS1068). Setup is running there and nobody can type. */
export function allowsFields(screen: BuiltIn | "custom"): boolean {
  return screen !== "progress";
}

/** Where `action` blocks (test buttons that run before the install) are allowed: welcome, license, folder, ready and custom pages. */
export function allowsActions(screen: BuiltIn | "custom"): boolean {
  return screen === "custom" || screen === "welcome" || screen === "license" || screen === "folder" || screen === "ready";
}

/** Where `button` blocks (they run click rules) are allowed: every screen but `progress`, as for fields. */
export function allowsButtons(screen: BuiltIn | "custom"): boolean {
  return screen !== "progress";
}

/** Why a block kind may not go onto a screen at all, or `undefined`. */
export function whyKindNot(screen: BuiltIn | "custom", kind: BlockKind): "field" | "action" | "button" | undefined {
  if (kind === "field" && !allowsFields(screen)) return "field";
  if (kind === "button" && !allowsButtons(screen)) return "button";
  if (kind === "action" && !allowsActions(screen)) return "action";
  return undefined;
}

/** Longest chain of blocks inside blocks (a top-level block has depth 1). */
export const MAX_DEPTH = 4;

export const SPACER_SIZES = ["small", "medium", "large"] as const;
export const TEXT_STYLES = ["body", "heading", "note"] as const;
export const IMAGE_ALIGNS = ["start", "center", "end"] as const;
export const BUTTON_STYLES = ["default", "primary", "link"] as const;
export const CALLOUT_KINDS = ["info", "success", "warning", "error"] as const;
export const LIST_MARKERS = ["bullet", "number", "check"] as const;
export const ACTION_RUNS = ["test-sql", "test-port", "test-http", "test-path"] as const;

const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);

/** The kind a block map has: its first kind key. `undefined` for something that is not a block. */
export function kindOf(o: unknown): BlockKind | undefined {
  if (!isObj(o)) return undefined;
  return BLOCK_KINDS.find((k) => k in o);
}

export interface BlockNode {
  /** `path` joined by dots; stable while the layout does not change. */
  key: string;
  /** Where the block lives (or will live) as an item of a `blocks:` list. */
  path: Path;
  kind: BlockKind;
  /** The block map as the document holds it (`{}` for a layout that is not written yet). */
  raw: Record<string, unknown>;
  /** Where the block's own data can be edited in the document. `undefined` while the layout is only the default. */
  dataPath: Path | undefined;
  /** True when the block exists only in the built-in default layout. */
  virtual: boolean;
  /** One line that says what the block is. */
  summary: string;
  /** Block `when`, or the field's own `when`. */
  when: string;
  field?: PageFieldModel;
  part?: PartName;
  /** `group` children. */
  children: BlockNode[];
  /** `columns` cells. */
  columns: BlockNode[][];
}

/** A list of blocks: the screen's own list, the children of a group or one column. */
export interface Container {
  path: Path;
  key: string;
  nodes: BlockNode[];
  /** The group or columns block that owns the list; `undefined` for the top level. */
  owner?: BlockNode;
  /** Column index inside `owner` when it is `columns`. */
  column?: number;
  /** Number of blocks above this list (0 for the top level). */
  depth: number;
}

/**
 * How the screen is stored right now.
 * - `blocks`: a `blocks:` list is written.
 * - `legacy`: a custom page with `fields:` and `actions:` only.
 * - `default`: a standard screen that has no `blocks:` (the built-in layout applies).
 */
export type Shape = "blocks" | "legacy" | "default";

export interface ScreenModel {
  /** `custom` for a page of `pages:`, otherwise the standard screen name. */
  screen: BuiltIn | "custom";
  shape: Shape;
  /** The mapping of the screen: `["pages", i]` or `["ui", "screens", name]`. */
  base: Path;
  /** Path of the `blocks:` list. */
  blocksPath: Path;
  nodes: BlockNode[];
  /** True when a standard screen writes anything under `ui.screens.<name>`. */
  customized: boolean;
  title: string;
  description: string;
  hidden: boolean;
  /** Number of `fields:` items of a legacy page (they come first in `nodes`). */
  legacyFields: number;
  /** True when `description` is written (an empty one then means "no subtitle"). Without it a standard screen keeps its built-in subtitle. */
  descriptionSet: boolean;
  /** Whether the content sits on the bordered card: the `card:` key, else the screen's own default (`SCREEN_CARD`). */
  card: boolean;
  /** Path of the `buttons:` list. */
  buttonsPath: Path;
  /** The footer: the written `buttons:` list, or the default set (every item `virtual`). */
  buttons: ButtonItem[];
  /**
   * True for a `welcome` list that names none of `logo`, `title`, `subtitle`, `hint`: the native UI then draws all four first.
   * They are the first four (virtual) nodes, and every other node has the path it will have once they are written (index + 4).
   */
  implicitHead: boolean;
}

/** Standard screens that draw their content on the bordered card by default (docs/ui-blocks.md, `card`). Custom pages always do. */
export const SCREEN_CARD: Record<BuiltIn, boolean> = {
  welcome: false,
  license: true,
  folder: false,
  ready: false,
  progress: false,
  finish: false,
  maint: false,
  fail: false,
  cancel: false,
};

const pathKey = (p: readonly (string | number)[]) => p.join(".");

function short(s: string, n = 48): string {
  const one = s.replace(/\s+/g, " ").trim();
  return one.length > n ? `${one.slice(0, n - 1)}…` : one;
}

function summaryOf(kind: BlockKind, o: Record<string, unknown>, field: PageFieldModel | undefined): string {
  switch (kind) {
    case "text":
      return short(str(o.text));
    case "field":
      return field ? short(field.label || field.id) : "";
    case "image":
      return short(str(o.image));
    case "link":
      return short(str(o.link));
    case "action":
      return short(str(isObj(o.action) ? o.action.label : ""));
    case "group":
      return short(str(o.group));
    case "columns":
      return String(Array.isArray(o.columns) ? o.columns.length : 0);
    case "spacer":
      return str(o.spacer);
    case "part":
      return str(o.part);
    case "button":
      return short(str(o.button));
    case "divider":
      return "";
    case "callout":
      return short(str(o.callout));
    case "list":
      return short(Array.isArray(o.list) && o.list.length > 0 ? str(o.list[0]) : "");
  }
}

/** Builds one node (and its children) from a block map. `dataBase` is where the map really is, when that differs from `path`. */
function readNode(item: unknown, path: Path, virtual: boolean, dataBase: Path | undefined): BlockNode | undefined {
  const kind = kindOf(item);
  if (!kind) return undefined;
  const o = item as Record<string, unknown>;
  const fieldRaw = kind === "field" ? o.field : undefined;
  const field = kind === "field" ? readField(fieldRaw, 0) : undefined;
  const when = kind === "field" ? str(isObj(fieldRaw) ? fieldRaw.when : "") : str(o.when);
  const real = dataBase ?? (virtual ? undefined : path);
  const node: BlockNode = {
    key: pathKey(path),
    path,
    kind,
    raw: o,
    dataPath: real === undefined ? undefined : kind === "field" || kind === "action" ? [...real, kind] : real,
    virtual,
    summary: summaryOf(kind, o, field),
    when,
    field,
    part: kind === "part" && (PART_NAMES as readonly string[]).includes(str(o.part)) ? (str(o.part) as PartName) : undefined,
    children: [],
    columns: [],
  };
  // Below a node that sits at a shifted place (see `ScreenModel.implicitHead`) the data lives at the unshifted path.
  const shifted = dataBase !== undefined;
  if (kind === "group") node.children = readBlockList(o.blocks, [...path, "blocks"], virtual, 0, shifted ? [...dataBase, "blocks"] : undefined);
  if (kind === "columns") node.columns = (Array.isArray(o.columns) ? o.columns : []).map((c, i) => readBlockList(c, [...path, "columns", i], virtual, 0, shifted ? [...dataBase, "columns", i] : undefined));
  return node;
}

/**
 * Reads a `blocks:` list. Items that are not blocks are skipped (the schema reports them).
 * `shift` puts every item that many places later in `path` (the list the document has once nodes are written in front of it); `dataList` is where the items really are.
 */
export function readBlockList(list: unknown, listPath: Path, virtual = false, shift = 0, dataList?: Path): BlockNode[] {
  const out: BlockNode[] = [];
  const real = dataList ?? (shift > 0 ? listPath : undefined);
  (Array.isArray(list) ? list : []).forEach((item, i) => {
    const n = readNode(item, [...listPath, i + shift], virtual, real ? [...real, i] : undefined);
    if (n) out.push(n);
  });
  return out;
}

/** Wrapper block for each field and action of a legacy page, in the order they get after conversion (fields, then actions). */
export function legacyBlocks(page: Record<string, unknown>): Record<string, unknown>[] {
  const fields = Array.isArray(page.fields) ? page.fields : [];
  const actions = Array.isArray(page.actions) ? page.actions : [];
  return [...fields.map((field) => ({ field })), ...actions.map((action) => ({ action }))];
}

/** The model of a custom page: `blocks:` when present, otherwise its `fields:` and `actions:` shown as blocks. */
export function readPageModel(page: CustomPage): ScreenModel {
  const base: Path = ["pages", page.index];
  const blocksPath: Path = [...base, "blocks"];
  const raw = page.raw;
  const buttonsPath: Path = [...base, "buttons"];
  const common = {
    screen: "custom" as const,
    base,
    blocksPath,
    customized: true,
    title: page.title,
    description: page.description,
    hidden: false,
    descriptionSet: "description" in raw,
    card: raw.card !== false,
    buttonsPath,
    buttons: readButtons(raw.buttons, buttonsPath, { screen: "custom" }),
    implicitHead: false,
  };
  if (Array.isArray(raw.blocks)) {
    return { ...common, shape: "blocks", nodes: readBlockList(raw.blocks, blocksPath), legacyFields: 0 };
  }
  const fields = Array.isArray(raw.fields) ? raw.fields : [];
  const actions = Array.isArray(raw.actions) ? raw.actions : [];
  const nodes: BlockNode[] = [];
  const add = (item: unknown, real: Path) => {
    const n = readNode(item, [...blocksPath, nodes.length], false, real);
    if (n) nodes.push(n);
  };
  fields.forEach((f, i) => add({ field: f }, [...base, "fields", i]));
  actions.forEach((a, i) => add({ action: a }, [...base, "actions", i]));
  // dataPath of a legacy field is the field map itself, not `<item>.field`.
  for (const n of nodes) n.dataPath = n.kind === "field" ? [...base, "fields", n.path[n.path.length - 1] as number] : [...base, "actions", (n.path[n.path.length - 1] as number) - fields.length];
  return { ...common, shape: "legacy", nodes, legacyFields: fields.length };
}

/** The model of a standard screen: `ui.screens.<name>` when it has blocks, otherwise the built-in default layout. */
export function readScreenModel(raw: Record<string, unknown>, screen: BuiltIn): ScreenModel {
  const ui = isObj(raw.ui) ? raw.ui : {};
  const screens = isObj(ui.screens) ? ui.screens : {};
  const entry = isObj(screens[screen]) ? (screens[screen] as Record<string, unknown>) : undefined;
  const base: Path = ["ui", "screens", screen];
  const blocksPath: Path = [...base, "blocks"];
  const buttonsPath: Path = [...base, "buttons"];
  const common = {
    screen,
    base,
    blocksPath,
    customized: entry !== undefined,
    title: str(entry?.title),
    description: str(entry?.description),
    hidden: entry?.hidden === true,
    legacyFields: 0,
    descriptionSet: entry !== undefined && "description" in entry,
    card: typeof entry?.card === "boolean" ? entry.card : SCREEN_CARD[screen],
    buttonsPath,
    buttons: readButtons(entry?.buttons, buttonsPath, { screen }),
  };
  if (entry && Array.isArray(entry.blocks)) {
    // A welcome list that names no hero part gets all four first (native rule): they show as the first nodes and the list moves down by four.
    if (screen === "welcome" && !namesHeroPart(entry.blocks)) {
      const head = readBlockList(HERO_PARTS.map((part) => ({ part })), blocksPath, true);
      return { ...common, implicitHead: true, shape: "blocks", nodes: [...head, ...readBlockList(entry.blocks, blocksPath, false, head.length)] };
    }
    return { ...common, implicitHead: false, shape: "blocks", nodes: readBlockList(entry.blocks, blocksPath) };
  }
  return { ...common, implicitHead: false, shape: "default", nodes: readBlockList(SCREEN_PARTS[screen].defaultLayout.map((part) => ({ part })), blocksPath, true) };
}

/** True when a `blocks:` list names a welcome hero part anywhere (also inside a group or a column). */
export function namesHeroPart(list: unknown): boolean {
  return (Array.isArray(list) ? list : []).some((item) => {
    if (!isObj(item)) return false;
    if (HERO_PARTS.includes(str(item.part) as PartName)) return true;
    if (namesHeroPart(item.blocks)) return true;
    return Array.isArray(item.columns) && item.columns.some(namesHeroPart);
  });
}

/** The `blocks:` value of the default layout of a standard screen. */
export function defaultLayoutValue(screen: BuiltIn): { part: PartName }[] {
  return SCREEN_PARTS[screen].defaultLayout.map((part) => ({ part }));
}

// ------------------------------------------------------------------ walking

/** Every list of the screen, top level first. */
export function containers(model: ScreenModel): Container[] {
  const out: Container[] = [{ path: model.blocksPath, key: pathKey(model.blocksPath), nodes: model.nodes, depth: 0 }];
  const walk = (nodes: BlockNode[], depth: number) => {
    for (const n of nodes) {
      if (n.kind === "group") {
        out.push({ path: [...n.path, "blocks"], key: pathKey([...n.path, "blocks"]), nodes: n.children, owner: n, depth: depth + 1 });
        walk(n.children, depth + 1);
      } else if (n.kind === "columns") {
        n.columns.forEach((c, i) => {
          const p = [...n.path, "columns", i];
          out.push({ path: p, key: pathKey(p), nodes: c, owner: n, column: i, depth: depth + 1 });
          walk(c, depth + 1);
        });
      }
    }
  };
  walk(model.nodes, 0);
  return out;
}

/** Every node of the screen in reading order. */
export function flatten(model: ScreenModel): BlockNode[] {
  const out: BlockNode[] = [];
  const walk = (nodes: BlockNode[]) => {
    for (const n of nodes) {
      out.push(n);
      if (n.kind === "group") walk(n.children);
      if (n.kind === "columns") n.columns.forEach(walk);
    }
  };
  walk(model.nodes);
  return out;
}

export function findNode(model: ScreenModel, key: string): BlockNode | undefined {
  return flatten(model).find((n) => n.key === key);
}

/** The list a node sits in and its index there. */
export function locate(model: ScreenModel, node: BlockNode): { container: Container; index: number } | undefined {
  const parent = node.path.slice(0, -1);
  const container = containers(model).find((c) => c.key === pathKey(parent));
  if (!container) return undefined;
  const index = container.nodes.findIndex((n) => n.key === node.key);
  return index < 0 ? undefined : { container, index };
}

/** Parts the screen's own table lists as required. */
export function isRequiredPart(model: ScreenModel, node: BlockNode): boolean {
  return node.kind === "part" && model.screen !== "custom" && node.part !== undefined && SCREEN_PARTS[model.screen].required.includes(node.part);
}

/** Parts of this screen that no block uses yet. */
export function freeParts(model: ScreenModel): PartName[] {
  if (model.screen === "custom") return [];
  const used = new Set(flatten(model).filter((n) => n.kind === "part").map((n) => n.part));
  const { required, optional } = SCREEN_PARTS[model.screen];
  return [...required, ...optional].filter((p) => !used.has(p));
}

function height(n: BlockNode): number {
  if (n.kind === "group") return 1 + Math.max(0, ...n.children.map(height));
  if (n.kind === "columns") return 1 + Math.max(0, ...n.columns.flat().map(height));
  return 1;
}

/** What a block asks for when it is placed: its kind, and for a part its name. */
export interface Placement {
  kind: BlockKind;
  part?: PartName;
  /** The block being moved, when it already exists. */
  node?: BlockNode;
  /** Levels the block brings with it (a new group has a child, so 2). */
  height?: number;
}

/** Why `placement` may not go into `target`, or `undefined` when it may. Used for the drop indicator and for the palette. */
export function whyNot(model: ScreenModel, placement: Placement, target: Container): "field" | "action" | "button" | "part" | "depth" | "columns" | "self" | "lastChild" | undefined {
  const { kind, node } = placement;
  const kindWhy = whyKindNot(model.screen, kind);
  if (kindWhy) return kindWhy;
  if (kind === "part") {
    if (model.screen === "custom" || !placement.part || ![...SCREEN_PARTS[model.screen].required, ...SCREEN_PARTS[model.screen].optional].includes(placement.part)) return "part";
    const used = flatten(model).some((n) => n.kind === "part" && n.part === placement.part && n.key !== node?.key);
    if (used) return "part";
  }
  const own = placement.height ?? (node ? height(node) : kind === "group" || kind === "columns" ? 2 : 1);
  if (target.depth + own > MAX_DEPTH) return "depth";
  if (kind === "columns" || (node && flatten({ ...model, nodes: [node] }).some((n) => n.kind === "columns"))) {
    // A columns block may not sit anywhere inside another columns block.
    const inside = containers(model).some((c) => c.owner?.kind === "columns" && (c.key === target.key || target.key.startsWith(c.key + ".")));
    if (inside) return "columns";
  }
  if (node) {
    const from = node.key;
    if (target.key === from || target.key.startsWith(from + ".")) return "self";
    // The last child of a group cannot leave it (a group needs a block); the group itself can be moved instead.
    const at = locate(model, node);
    if (at && at.container.owner?.kind === "group" && at.container.nodes.length === 1 && at.container.key !== target.key) return "lastChild";
  }
  return undefined;
}

/** A gap in a list: insert before the item at `index` (`index` = length means the end). */
export interface Drop {
  container: Path;
  index: number;
}

/** Where a block goes when it moves one step: inside a neighbouring group or columns, past it, or out at the edges. */
export function stepTarget(model: ScreenModel, node: BlockNode, dir: -1 | 1): Drop | undefined {
  const at = locate(model, node);
  if (!at) return undefined;
  const { container, index } = at;
  const next = container.nodes[index + dir];
  const ok = (c: Container | undefined) => c !== undefined && whyNot(model, { kind: node.kind, part: node.part, node }, c) === undefined;
  const all = containers(model);
  const byKey = (p: Path) => all.find((c) => c.key === pathKey(p));
  if (next) {
    // Step into a group or the first (down) or last (up) column of a columns block, when it accepts the block.
    if (next.kind === "group") {
      const c = byKey([...next.path, "blocks"]);
      if (ok(c)) return { container: c!.path, index: dir === 1 ? 0 : c!.nodes.length };
    } else if (next.kind === "columns" && next.columns.length > 0) {
      const c = byKey([...next.path, "columns", dir === 1 ? 0 : next.columns.length - 1]);
      if (ok(c)) return { container: c!.path, index: dir === 1 ? 0 : c!.nodes.length };
    }
    return { container: container.path, index: dir === 1 ? index + 2 : index - 1 };
  }
  // At an edge: step out to before or after the owner, when there is one and the block may sit there.
  const owner = container.owner;
  if (!owner) return undefined;
  const outer = locate(model, owner);
  if (!outer) return undefined;
  if (!ok(outer.container)) return undefined;
  return { container: outer.container.path, index: dir === 1 ? outer.index + 1 : outer.index };
}

/** The index the block ends up at after a move to `drop` within its own list, or in another list. */
export function finalIndex(from: Path, drop: Drop): number {
  const sameList = from.slice(0, -1).join(".") === drop.container.join(".");
  const i = from[from.length - 1] as number;
  return sameList && drop.index > i ? drop.index - 1 : drop.index;
}

/** `target` rewritten for the document after the item at `removed` has been taken out. */
export function afterRemoval(removed: Path, target: Drop): Drop {
  const parent = removed.slice(0, -1);
  const i = removed[removed.length - 1] as number;
  const c = target.container;
  if (c.length === parent.length && parent.every((s, k) => c[k] === s)) return { container: c, index: target.index > i ? target.index - 1 : target.index };
  if (c.length > parent.length && parent.every((s, k) => c[k] === s)) {
    const j = c[parent.length];
    if (typeof j === "number" && j > i) {
      const next = c.slice();
      next[parent.length] = j - 1;
      return { container: next, index: target.index };
    }
  }
  return target;
}

/** Ids of every field of every page and screen (property names are unique across all of them). */
export function usedFieldIds(raw: Record<string, unknown>): Set<string> {
  const ids = new Set<string>();
  const walk = (list: unknown) => {
    for (const item of Array.isArray(list) ? list : []) {
      if (!isObj(item)) continue;
      if (isObj(item.field)) ids.add(str(item.field.id));
      if (Array.isArray(item.blocks)) walk(item.blocks);
      if (Array.isArray(item.columns)) item.columns.forEach(walk);
    }
  };
  for (const p of Array.isArray(raw.pages) ? raw.pages : []) {
    if (!isObj(p)) continue;
    for (const f of Array.isArray(p.fields) ? p.fields : []) if (isObj(f)) ids.add(str(f.id));
    walk(p.blocks);
  }
  const ui = isObj(raw.ui) ? raw.ui : {};
  for (const s of Object.values(isObj(ui.screens) ? ui.screens : {})) if (isObj(s)) walk(s.blocks);
  return ids;
}

/** `FIELD_n` that no field uses. */
export function nextFieldId(raw: Record<string, unknown>): string {
  const used = usedFieldIds(raw);
  let n = 1;
  while (used.has(`FIELD_${n}`)) n++;
  return `FIELD_${n}`;
}

/** What the palette offers. `simple` items show in both modes. */
export interface PaletteItem {
  id: string;
  kind: BlockKind;
  simple: boolean;
  /** For a field: its type. */
  fieldType?: "text" | "checkbox" | "choice" | "password" | "path" | "multiline";
  /** For a text block: the style it starts with. */
  textStyle?: "heading";
  /** For a columns block: how many columns it starts with (default 2). */
  columnCount?: 2 | 3;
  part?: PartName;
  /** Set when the screen does not take this kind of element: the item shows disabled, with the reason as its tooltip. */
  disabled?: "field" | "action" | "button";
}

const PALETTE: readonly PaletteItem[] = [
  { id: "text", kind: "text", simple: true },
  { id: "heading", kind: "text", simple: true, textStyle: "heading" },
  { id: "field-text", kind: "field", simple: true, fieldType: "text" },
  { id: "field-checkbox", kind: "field", simple: true, fieldType: "checkbox" },
  { id: "field-choice", kind: "field", simple: true, fieldType: "choice" },
  { id: "image", kind: "image", simple: true },
  { id: "action", kind: "action", simple: true },
  { id: "block-button", kind: "button", simple: true },
  { id: "callout", kind: "callout", simple: true },
  { id: "list", kind: "list", simple: true },
  { id: "divider", kind: "divider", simple: true },
  { id: "group", kind: "group", simple: true },
  { id: "columns", kind: "columns", simple: true, columnCount: 2 },
  { id: "spacer", kind: "spacer", simple: true },
  { id: "link", kind: "link", simple: false },
  { id: "field-path", kind: "field", simple: false, fieldType: "path" },
  { id: "field-password", kind: "field", simple: false, fieldType: "password" },
  { id: "field-multiline", kind: "field", simple: false, fieldType: "multiline" },
  { id: "columns-3", kind: "columns", simple: false, columnCount: 3 },
];

/** Palette entries for a screen: the short list in simple mode, everything it allows (parts included) in advanced mode. */
export function paletteFor(model: ScreenModel, advanced: boolean): PaletteItem[] {
  // Inputs and test buttons stay in the list on a screen that refuses them, disabled, so the person sees why instead of a missing item.
  const items = PALETTE.filter((p) => advanced || p.simple).map((p): PaletteItem => {
    const disabled = whyKindNot(model.screen, p.kind);
    return disabled ? { ...p, disabled } : p;
  });
  // The "launch the program" check box and a removed welcome hero line are offered in the simple list too: people add them back on purpose.
  const parts = freeParts(model).map((part): PaletteItem => ({ id: `part-${part}`, kind: "part", simple: part === "launchApp" || isHeroPart(part), part }));
  return [...items, ...parts.filter((p) => advanced || p.simple)];
}

/** A new block map for a palette item. `text` is the localized default text. */
export function newBlockValue(
  item: PaletteItem,
  text: { text: string; field: string; heading: string; link: string; action: string; /** Text of a new heading (defaults to `heading`). */ headingText?: string; button?: string; callout?: string; item?: string },
  fieldId: string,
  blockId = "button-1",
): Record<string, unknown> {
  switch (item.kind) {
    case "text":
      return item.textStyle === "heading" ? { text: text.headingText ?? text.heading, style: "heading" } : { text: text.text };
    case "field":
      return { field: { id: fieldId, label: text.field, type: item.fieldType ?? "text", ...(item.fieldType === "choice" ? { options: ["A", "B"] } : {}) } };
    case "image":
      // No file is invented: the block shows a "choose an image" state until the user picks one.
      return { image: "" };
    case "link":
      return { link: text.link, url: "https://example.com" };
    case "action":
      // `run` stays unset (the properties ask for it) instead of a value that may not fit.
      return { action: { label: text.action } };
    case "group":
      return { group: text.heading, blocks: [{ text: text.text }] };
    case "columns":
      return { columns: item.columnCount === 3 ? [[{ text: text.text }], [{ text: text.text }], [{ text: text.text }]] : [[{ text: text.text }], [{ text: text.text }]] };
    case "spacer":
      return { spacer: "medium" };
    case "part":
      return { part: item.part };
    case "button":
      return { button: text.button ?? text.action, id: blockId };
    case "divider":
      return { divider: true };
    case "callout":
      return { callout: text.callout ?? text.text };
    case "list": {
      const one = text.item ?? text.text;
      return { list: [one, one] };
    }
  }
}
