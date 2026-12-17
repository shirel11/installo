// Pure model of the Install steps page: the `steps:` list (operations during the install) and the `checks:` lists (validation).
// The YAML shape is the contract of the installer; this file only reads it forgivingly and decides where each item sits on the timeline.
import { str } from "../../doc/model";
import { readField, readPages, type FieldType } from "../experience/flow";

export type Path = (string | number)[];

/** The kinds of a step: exactly one of these keys is written, and its value is what the step works on. */
export const STEP_KINDS = ["copy", "createFolder", "delete", "writeFile", "run", "closeApp"] as const;
export type StepKind = (typeof STEP_KINDS)[number];

/** The kinds of a check. */
export const CHECK_KINDS = ["folderExists", "fileExists", "contains", "notContains", "empty", "writable", "freeSpaceMb", "matches", "equals", "notEquals", "portFree", "reachable", "script"] as const;
export type CheckKind = (typeof CHECK_KINDS)[number];

/** Where a step sits between the install start and the install end. */
export const STAGES = ["beforeFiles", "afterFiles", "end"] as const;
export type Stage = (typeof STAGES)[number];

/** The modes a step can run in (`on:`). */
export const RUN_MODES = ["install", "upgrade", "repair", "uninstall"] as const;
export type RunMode = (typeof RUN_MODES)[number];

/** The mode the page shows (the switch at the top). Repair has no lane of its own. */
export type ViewMode = "install" | "upgrade" | "uninstall";

/** The lanes of the timeline that hold steps. `uninstall` holds the steps that only run when setup is removed. */
export type StepLane = Stage | "uninstall";

export const STEP_ID = /^[a-z0-9_-]{1,32}$/;

/** Kinds that create something on the machine, so setup keeps a record of it and can remove exactly that later. */
export const CREATING: readonly StepKind[] = ["copy", "createFolder", "writeFile"];

const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);

/** The value at an address of a plain object tree. */
export function getIn(raw: unknown, path: readonly (string | number)[]): unknown {
  let cur: unknown = raw;
  for (const seg of path) {
    if (cur === null || typeof cur !== "object") return undefined;
    cur = (cur as Record<string | number, unknown>)[seg];
  }
  return cur;
}

/** The text of a list or a single value, as a list of non empty texts. */
export function textList(v: unknown): string[] {
  const items = Array.isArray(v) ? v.map(str) : typeof v === "string" ? [v] : [];
  return items.map((x) => x.trim()).filter((x) => x !== "");
}

export interface StepItem {
  index: number;
  id: string;
  /** The kind keys the item holds (one when it is well formed). */
  kinds: StepKind[];
  kind: StepKind | undefined;
  /** What the kind works on (`copy: <value>`). */
  value: string;
  to: string;
  at: Stage;
  on: RunMode[];
  when: string;
  status: string;
  include: string[];
  exclude: string[];
  overwrite: string;
  onUninstall: "remove" | "keep";
  args: string;
  rollback: string;
  raw: Record<string, unknown>;
}

/** The stage of a step: `afterFiles` when it is missing or unknown. */
export const stageOf = (v: unknown): Stage => STAGES.find((s) => s === v) ?? "afterFiles";

/** The modes of a step (`on:` text or list): `install` when missing. */
export function modesOf(v: unknown): RunMode[] {
  const listed = Array.isArray(v) ? v.map(str) : typeof v === "string" && v !== "" ? [v] : [];
  const known = RUN_MODES.filter((m) => listed.includes(m));
  return known.length === 0 ? ["install"] : known;
}

/** Forgiving read of the top-level `steps:` list. */
export function readSteps(raw: Record<string, unknown>): StepItem[] {
  const list = Array.isArray(raw.steps) ? raw.steps : [];
  return list.map((x, index) => {
    const o = isObj(x) ? x : {};
    const kinds = STEP_KINDS.filter((k) => o[k] !== undefined);
    const kind = kinds[0];
    return {
      index,
      id: str(o.id),
      kinds,
      kind,
      value: kind ? str(o[kind]) : "",
      to: str(o.to),
      at: stageOf(o.at),
      on: modesOf(o.on),
      when: str(o.when),
      status: str(o.status),
      include: textList(o.include),
      exclude: textList(o.exclude),
      overwrite: str(o.overwrite),
      onUninstall: o.onUninstall === "keep" ? "keep" : "remove",
      args: str(o.arguments),
      rollback: str(o.rollback),
      raw: o,
    };
  });
}

/** True for a step that runs only when setup is removed: it has a lane of its own. */
export const isUninstallOnly = (s: StepItem): boolean => s.on.length === 1 && s.on[0] === "uninstall";

/** The lane a step is edited in. A step that also runs at other times stays in its stage lane. */
export const laneOf = (s: StepItem): StepLane => (isUninstallOnly(s) ? "uninstall" : s.at);

export interface CheckItem {
  index: number;
  id: string;
  kinds: CheckKind[];
  kind: CheckKind | undefined;
  /** The raw value of the kind key (a boolean, a number, a text or a list). */
  kindValue: unknown;
  value: string;
  on: string;
  message: string;
  severity: "error" | "warning";
  when: string;
  args: string;
  list: string[];
  raw: Record<string, unknown>;
}

/** Forgiving read of a `checks:` list. */
export function readChecks(list: unknown): CheckItem[] {
  return (Array.isArray(list) ? list : []).map((x, index) => {
    const o = isObj(x) ? x : {};
    const kinds = CHECK_KINDS.filter((k) => o[k] !== undefined);
    const kind = kinds[0];
    return {
      index,
      id: str(o.id),
      kinds,
      kind,
      kindValue: kind ? o[kind] : undefined,
      value: str(o.value),
      on: str(o.on),
      message: str(o.message),
      severity: o.severity === "warning" ? "warning" : "error",
      when: str(o.when),
      args: str(o.arguments),
      list: textList(kind ? o[kind] : undefined),
      raw: o,
    };
  });
}

/** The screens a top-level check can wait for, besides the custom pages. */
export const CHECK_SCREENS = ["welcome", "license", "folder", "ready"] as const;

/** The default screen of a top-level check. */
export const DEFAULT_CHECK_SCREEN = "ready";

/** A field of the project with the place it lives at. */
export interface PathField {
  id: string;
  label: string;
  type: FieldType;
  /** The custom page it is on. */
  pageId: string;
  pageTitle: string;
  pageIndex: number;
  /** The address of the field map in the document (`pages.0.blocks.1.field`). */
  path: Path;
}

/** Every field of every custom page with its address (blocks and the old `fields:` list), in document order. */
export function readPageFields(raw: Record<string, unknown>): PathField[] {
  const out: PathField[] = [];
  readPages(raw).forEach((page) => {
    const title = page.title !== "" && !page.title.includes("${") ? page.title : page.id;
    const add = (f: unknown, path: Path) => {
      const m = readField(f, 0);
      if (m.id !== "") out.push({ id: m.id, label: m.label.includes("${") ? "" : m.label, type: m.type, pageId: page.id, pageTitle: title, pageIndex: page.index, path });
    };
    const walk = (blocks: unknown, base: Path) => {
      (Array.isArray(blocks) ? blocks : []).forEach((b, i) => {
        if (!isObj(b)) return;
        if (isObj(b.field)) add(b.field, [...base, i, "field"]);
        if (Array.isArray(b.blocks)) walk(b.blocks, [...base, i, "blocks"]);
        if (Array.isArray(b.columns)) b.columns.forEach((c, ci) => walk(c, [...base, i, "columns", ci]));
      });
    };
    (Array.isArray(page.raw.fields) ? page.raw.fields : []).forEach((f, i) => add(f, ["pages", page.index, "fields", i]));
    walk(page.raw.blocks, ["pages", page.index, "blocks"]);
  });
  return out;
}

/** The property name inside a value that is exactly `[NAME]`, else undefined. */
export function propertyOf(value: string): string | undefined {
  return /^\[([A-Za-z_][A-Za-z0-9_]*)\]$/.exec(value.trim())?.[1];
}

/** A step id suggested from the kind (`copy`, `copy-2`...), unique among `used`. */
export function uniqueStepId(kind: string, used: Iterable<string>): string {
  const taken = new Set(used);
  const base = kind.replace(/([a-z])([A-Z])/g, "$1-$2").toLowerCase();
  if (!taken.has(base)) return base;
  let n = 2;
  while (taken.has(`${base}-${n}`)) n++;
  return `${base}-${n}`;
}

/** Whether a step runs in a mode. */
export const runsIn = (s: StepItem, mode: ViewMode): boolean => s.on.includes(mode);

/** What a mode note says about a step: whether it runs, and what happens to what it made earlier. */
export type ModeNote =
  | "runs"
  | "notNow"
  | "notNowStays"
  | "refreshes"
  | "removedBack"
  | "staysAfterRemoval"
  | "undoneByRollback"
  | "runsOnRemoval"
  | "installOnly";

/** The one line of the mode switch for a step. `undefined` for a step that simply runs in the mode (nothing to explain). */
export function stepModeNote(s: StepItem, mode: ViewMode): { note: ModeNote | undefined; dim: boolean } {
  const creates = s.kind !== undefined && CREATING.includes(s.kind);
  const runs = runsIn(s, mode);
  if (mode === "install") return { note: runs ? undefined : "installOnly", dim: !runs };
  if (mode === "upgrade") {
    if (runs) return { note: creates ? "refreshes" : "runs", dim: false };
    return { note: creates ? "notNowStays" : "notNow", dim: true };
  }
  // Uninstall: what setup made is removed by itself, so a step that does not run still has something to say.
  if (runs) return { note: "runsOnRemoval", dim: false };
  if (creates) return { note: s.onUninstall === "keep" ? "staysAfterRemoval" : "removedBack", dim: true };
  if (s.kind === "run" && s.rollback !== "") return { note: "undoneByRollback", dim: true };
  return { note: "notNow", dim: true };
}

/** Whether a page is shown in the upgrade flow (a page with `flow: install` is not). */
export function pageInUpgrade(raw: Record<string, unknown>, pageId: string): boolean {
  const page = readPages(raw).find((p) => p.id === pageId);
  return page === undefined || page.flow !== "install";
}

/** What a mode does to a check: checks run while installing; on upgrade only those whose page is part of the upgrade flow; never when removing. */
export function checkModeNote(mode: ViewMode, pageId: string | undefined, raw: Record<string, unknown>): { note: "installNote" | "upgradeRuns" | "upgradeSkipped" | "removalNone"; dim: boolean } {
  if (mode === "uninstall") return { note: "removalNone", dim: true };
  if (mode === "install") return { note: "installNote", dim: false };
  const inFlow = pageId === undefined || pageInUpgrade(raw, pageId);
  return { note: inFlow ? "upgradeRuns" : "upgradeSkipped", dim: !inFlow };
}

/** True when a value names a drive root or a system folder that a `delete` must never touch (an Error of the build when static). */
export function isDangerousTarget(value: string): boolean {
  const v = value.trim().replace(/[\\/]+$/, "");
  if (/^[A-Za-z]:$/.test(v)) return true;
  return /^\[(WindowsFolder|System32Folder|SystemFolder|ProgramFilesFolder|ProgramFiles64Folder|ProgramFiles6432Folder|ProfileFolder|PersonalFolder|DesktopFolder|AppDataFolder|LocalAppDataFolder)\]$/i.test(v);
}

export interface Hint {
  /** The text key (`steps.hint.*`). */
  key: string;
  params?: Record<string, string | number>;
  /** A one click repair the card offers. */
  fix?: "addId";
}

/** Whether a regular expression text can be compiled (the installer uses .NET; this catches the plain mistakes). */
export function validPattern(text: string): boolean {
  try {
    new RegExp(text);
    return true;
  } catch {
    return false;
  }
}

/** Kinds of a check that work on a folder (or a drive), so they make no sense on a field that holds something else. */
export const FOLDER_CHECKS: readonly CheckKind[] = ["folderExists", "contains", "notContains", "empty", "writable", "freeSpaceMb"];

export interface CheckContext {
  /** The type of the field the check belongs to (a field level check). */
  fieldType?: FieldType;
  /** The fields of the project, for a `[NAME]` value. */
  fields: readonly PathField[];
  /** The ids of every check and step, to find a duplicate. */
  ids: ReadonlyMap<string, number>;
  /** The page ids and screen names a top-level check may wait for. */
  screens: readonly string[];
  /** Whether the project has `.ps1` assets. */
  scripts: readonly string[];
}

/** The problems of a check that can be seen without building: a missing message, a folder check on a field that is not a path, a bad pattern. */
/** True for what `contains` takes: a path inside the checked folder, with no drive, no leading slash, no `..` and no `[PROPERTY]`. */
export const isRelativeEntry = (entry: string): boolean => !/^[A-Za-z]:|^[\\/]|(^|[\\/])\.\.([\\/]|$)|["<>|[\]]/.test(entry.trim());

/** An entry as `contains` takes it: a leading `[PROPERTY]\` (the checked folder itself) and leading slashes are dropped. */
export const relativeEntry = (entry: string): string => entry.trim().replace(/^\[[A-Za-z_][A-Za-z0-9_.]*\][\\/]*/, "").replace(/^[\\/]+/, "");

export function checkHints(c: CheckItem, scope: "top" | "field", ctx: CheckContext): Hint[] {
  const out: Hint[] = [];
  if (c.kinds.length === 0) out.push({ key: "steps.hint.noKind" });
  else if (c.kinds.length > 1) out.push({ key: "steps.hint.manyKinds" });
  const kind = c.kind;
  if (c.message.trim() === "") out.push({ key: "steps.hint.messageMissing" });
  if (scope === "top") {
    if (c.value.trim() === "") out.push({ key: "steps.hint.valueMissing.check" });
    if (c.on !== "" && !ctx.screens.includes(c.on)) out.push({ key: "steps.hint.unknownScreen", params: { screen: c.on } });
  }
  if (kind && FOLDER_CHECKS.includes(kind)) {
    const target = scope === "field" ? ctx.fieldType : ctx.fields.find((f) => f.id === propertyOf(c.value))?.type;
    if (target !== undefined && target !== "path") out.push({ key: "steps.hint.notAPath", params: { kind: kind } });
  }
  if ((kind === "contains" || kind === "notContains") && c.list.length === 0) out.push({ key: "steps.hint.listEmpty" });
  const absolute = kind === "contains" || kind === "notContains" ? c.list.find((x) => !isRelativeEntry(x)) : undefined;
  if (absolute !== undefined) out.push({ key: "steps.hint.listNotRelative", params: { entry: absolute } });
  if (kind === "matches" && (c.kindValue === "" || (typeof c.kindValue === "string" && !validPattern(c.kindValue)))) out.push({ key: c.kindValue === "" ? "steps.hint.patternMissing" : "steps.hint.badPattern" });
  if (kind === "freeSpaceMb" && !(typeof c.kindValue === "number" && c.kindValue > 0)) out.push({ key: "steps.hint.sizeMissing" });
  if (kind === "script" && str(c.kindValue).trim() === "") out.push({ key: "steps.hint.scriptMissing" });
  if ((kind === "equals" || kind === "notEquals") && str(c.kindValue) === "") out.push({ key: "steps.hint.textMissing" });
  if (c.id !== "" && !STEP_ID.test(c.id)) out.push({ key: "steps.hint.idInvalid" });
  else if (c.id !== "" && (ctx.ids.get(c.id) ?? 0) > 1) out.push({ key: "steps.hint.duplicateId", params: { id: c.id } });
  return out;
}

export interface StepContext {
  ids: ReadonlyMap<string, number>;
}

/** The problems of a step that can be seen without building: a missing target, a duplicate id, a delete of a system folder. */
export function stepHints(s: StepItem, ctx: StepContext): Hint[] {
  const out: Hint[] = [];
  if (s.kinds.length === 0) return [{ key: "steps.hint.noKind" }];
  if (s.kinds.length > 1) out.push({ key: "steps.hint.manyKinds" });
  const kind = s.kind!;
  if (s.value.trim() === "") out.push({ key: `steps.hint.valueMissing.${kind}` });
  if (kind === "copy" && s.to.trim() === "") out.push({ key: "steps.hint.toMissing" });
  if (kind === "delete" && isDangerousTarget(s.value)) out.push({ key: "steps.hint.dangerous" });
  if (kind === "run" && s.at === "beforeFiles" && s.value !== "" && !/^(\[|\$\{|[A-Za-z]:|\\\\)/.test(s.value.trim())) out.push({ key: "steps.hint.notInstalledYet" });
  if (s.id === "") out.push({ key: "steps.hint.idMissing", fix: "addId" });
  else if (!STEP_ID.test(s.id)) out.push({ key: "steps.hint.idInvalid" });
  else if ((ctx.ids.get(s.id) ?? 0) > 1) out.push({ key: "steps.hint.duplicateId", params: { id: s.id } });
  if (s.on.length === 0) out.push({ key: "steps.hint.noMode" });
  return out;
}

/** How many times each id is used by steps and checks together (a duplicate is more than one). */
export function idCounts(steps: readonly StepItem[], checkLists: readonly (readonly CheckItem[])[]): Map<string, number> {
  const counts = new Map<string, number>();
  const bump = (id: string) => id !== "" && counts.set(id, (counts.get(id) ?? 0) + 1);
  steps.forEach((s) => bump(s.id));
  checkLists.forEach((l) => l.forEach((c) => bump(c.id)));
  return counts;
}

/** A property name suggested from a label (`Toolkit folder` becomes `TOOLKIT_FOLDER`), unique among `used`. */
export function suggestPropertyName(label: string, used: Iterable<string>): string {
  const taken = new Set(used);
  const base =
    label
      .normalize("NFKD")
      .replace(/[^A-Za-z0-9]+/g, "_")
      .replace(/^_+|_+$/g, "")
      .toUpperCase()
      .slice(0, 40) || "FOLDER_PATH";
  const start = /^[0-9]/.test(base) ? `P_${base}` : base;
  if (!taken.has(start)) return start;
  let n = 2;
  while (taken.has(`${start}_${n}`)) n++;
  return `${start}_${n}`;
}

/** Megabytes as people say them: whole gigabytes as GB, else MB. */
export function formatMb(mb: number): { value: number; unit: "GB" | "MB" } {
  return mb >= 1024 && mb % 1024 === 0 ? { value: mb / 1024, unit: "GB" } : { value: mb, unit: "MB" };
}
