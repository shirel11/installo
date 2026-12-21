// Document edits of the Install steps page. Same rules as actionEdits.ts: every function returns a builder for `store.edit`,
// one user action is one composed edit (one undo), and a list key goes away with its last item.
import { composeEdits, type TextEdit, type YamlDoc } from "../../doc/yamlDoc";
import { uniquePageId, readPages } from "../experience/flow";
import {
  CHECK_KINDS,
  STEP_KINDS,
  readPageFields,
  getIn,
  readSteps,
  uniqueStepId,
  type CheckKind,
  type Path,
  type PathField,
  type RunMode,
  type Stage,
  type StepKind,
} from "./model";

export type Builder = (doc: YamlDoc) => TextEdit[];
type Step = (doc: YamlDoc) => TextEdit[];

/** Writes a value at a key whatever it held (a text becomes a list and the other way round). */
function put(d: YamlDoc, path: Path, value: unknown): TextEdit[] {
  return d.has(path) ? d.replace(path, value) : d.set(path, value);
}

const run = (steps: Step[]): Builder => (d) => composeEdits(d.text, steps);

export const STEPS_PATH: Path = ["steps"];
export const CHECKS_PATH: Path = ["checks"];

/** Adds an item to the list at `listPath` (the end by default); a missing list is created. */
export function addItem(listPath: Path, item: Record<string, unknown>, index?: number): Builder {
  return (d) => (d.has(listPath) ? d.insertItem(listPath, item, index) : d.set(listPath, [item]));
}

/** Removes item `index`; the list key goes with the last one. */
export function removeListItem(listPath: Path, index: number): Builder {
  return (d) => {
    const list = d.get(listPath);
    if (!Array.isArray(list)) return [];
    return list.length <= 1 ? (d.has(listPath) ? d.remove(listPath) : []) : d.removeItem(listPath, index, false);
  };
}

/** Moves item `from` so that it ends up at `to`. */
export function moveListItem(listPath: Path, from: number, to: number): Builder {
  return (d) => (from === to ? [] : d.moveItem(listPath, from, to));
}

/** A copy of an item right after it. `change` adjusts the copy (a new id for a step). */
export function duplicateListItem(listPath: Path, index: number, change?: (copy: Record<string, unknown>) => void): Builder {
  return (d) => {
    const item = d.get([...listPath, index]);
    if (item === undefined) return [];
    const copy = JSON.parse(JSON.stringify(item)) as Record<string, unknown>;
    change?.(copy);
    return d.insertItem(listPath, copy, index + 1);
  };
}

/** Turns a check of a field into a general check on the same answer (`value: [PROPERTY]`, same page), so what it checks can be changed. */
export function detachCheck(listPath: Path, index: number, property: string, pageId: string): Builder {
  return (d) => {
    const item = d.get([...listPath, index]);
    if (item === null || typeof item !== "object" || Array.isArray(item)) return [];
    const top = { value: `[${property}]`, on: pageId, ...(item as Record<string, unknown>) };
    return run([removeListItem(listPath, index), addItem(CHECKS_PATH, top)])(d);
  };
}

/** Replaces item `index` with a new map. */
export function replaceListItem(listPath: Path, index: number, item: Record<string, unknown>): Builder {
  return (d) => d.replace([...listPath, index], item);
}

// ------------------------------------------------------------------------- defaults

/** What the seed texts of a new item need: the text of the language of the project, and the answers a path can come from. */
export interface SeedContext {
  /** Text for a message by check kind (in the language of the project). */
  message: (kind: CheckKind) => string;
  /** The first folder field of the project, as `[NAME]`. */
  folderRef?: string;
  /** The first `.ps1` asset, as `${asset:Name}`. */
  script?: string;
}

const PATH_KINDS: readonly CheckKind[] = ["folderExists", "fileExists", "contains", "notContains", "empty", "writable", "freeSpaceMb"];

/** The value of a new check kind: the thing the check compares against. */
export function defaultKindValue(kind: CheckKind, seed: SeedContext): unknown {
  switch (kind) {
    case "folderExists":
    case "fileExists":
    case "empty":
    case "writable":
    case "portFree":
    case "reachable":
      return true;
    case "contains":
    case "notContains":
      return [];
    case "freeSpaceMb":
      return 1000;
    case "script":
      return seed.script ?? "";
    default:
      return "";
  }
}

/** A new check. A top level check gets a `value` to check; a field level check checks its field. */
export function newCheck(kind: CheckKind, scope: "top" | "field", seed: SeedContext): Record<string, unknown> {
  const out: Record<string, unknown> = {};
  if (scope === "top") out.value = PATH_KINDS.includes(kind) ? "[INSTALLDIR]" : (seed.folderRef ?? "");
  out[kind] = defaultKindValue(kind, seed);
  out.message = seed.message(kind);
  return out;
}

/** The default value of the key of a step kind, and the keys that go with it. */
export function newStep(kind: StepKind, stage: Stage | "uninstall", used: Iterable<string>, seed: SeedContext): Record<string, unknown> {
  const out: Record<string, unknown> = { id: uniqueStepId(kind, used) };
  if (stage === "uninstall") out.on = "uninstall";
  else if (stage !== "afterFiles") out.at = stage;
  switch (kind) {
    case "copy":
      out.copy = seed.folderRef ?? "";
      out.to = "[INSTALLDIR]";
      break;
    case "createFolder":
      out.createFolder = "[INSTALLDIR]\\data";
      break;
    case "delete":
      out.delete = "";
      break;
    case "writeFile":
      out.writeFile = "[INSTALLDIR]\\settings.txt";
      out.content = "";
      break;
    case "run":
      out.run = seed.script ?? "";
      break;
    case "closeApp":
      out.closeApp = "";
      break;
  }
  return out;
}

/** Keys every step and check keeps when its kind changes. */
const KEEP_STEP = ["id", "at", "on", "when", "status", "onError"];
const KEEP_CHECK = ["id", "value", "on", "when", "severity", "message"];

/** The same step with another kind: the common keys stay, the keys of the old kind go. */
export function withStepKind(item: Record<string, unknown>, kind: StepKind, seed: SeedContext): Record<string, unknown> {
  const fresh = newStep(kind, "afterFiles", [], seed);
  const out: Record<string, unknown> = {};
  for (const k of KEEP_STEP) if (item[k] !== undefined) out[k] = item[k];
  for (const [k, v] of Object.entries(fresh)) if (!KEEP_STEP.includes(k)) out[k] = v;
  return out;
}

/** The same check with another kind. */
export function withCheckKind(item: Record<string, unknown>, kind: CheckKind, scope: "top" | "field", seed: SeedContext): Record<string, unknown> {
  const out: Record<string, unknown> = {};
  for (const k of KEEP_CHECK) if (item[k] !== undefined) out[k] = item[k];
  out[kind] = defaultKindValue(kind, seed);
  if (scope === "top" && out.value === undefined) out.value = PATH_KINDS.includes(kind) ? "[INSTALLDIR]" : (seed.folderRef ?? "");
  // The order a person writes it: id, value, on, the kind, the message, the severity, then the rest.
  const ordered: Record<string, unknown> = {};
  for (const key of ["id", "value", "on", kind, "message", "severity"]) if (out[key] !== undefined) ordered[key] = out[key];
  for (const [key, v] of Object.entries(out)) if (!(key in ordered)) ordered[key] = v;
  return ordered;
}

/** Whether a key is one of the kind keys (steps or checks). */
export const isKindKey = (k: string): boolean => (STEP_KINDS as readonly string[]).includes(k) || (CHECK_KINDS as readonly string[]).includes(k);

// ------------------------------------------------------------------------- stage and modes

/** Writes the stage of a step: the default `afterFiles` is written by taking the key out. */
export function setStage(index: number, stage: Stage): Builder {
  return (d) => {
    const path = [...STEPS_PATH, index, "at"];
    if (stage === "afterFiles") return d.has(path) ? d.remove(path) : [];
    return put(d, path, stage);
  };
}

/** Writes the modes of a step: `install` alone is the default and takes the key out; one mode is text, several are a list. */
export function setModes(index: number, modes: readonly RunMode[]): Builder {
  return (d) => {
    const path = [...STEPS_PATH, index, "on"];
    if (modes.length === 0 || (modes.length === 1 && modes[0] === "install")) return d.has(path) ? d.remove(path) : [];
    return put(d, path, modes.length === 1 ? modes[0]! : [...modes]);
  };
}

/** Moves a step to another lane: a stage of the install, or "when setup is removed". */
export function moveToLane(index: number, lane: Stage | "uninstall"): Builder {
  const on = [...STEPS_PATH, index, "on"];
  return run([
    (d) => {
      if (lane === "uninstall") return put(d, on, "uninstall");
      const was = d.get(on);
      const onlyUninstall = was === "uninstall" || (Array.isArray(was) && was.length === 1 && was[0] === "uninstall");
      return onlyUninstall ? d.remove(on) : [];
    },
    ...(lane === "uninstall" ? [] : [setStage(index, lane)]),
  ]);
}

// ------------------------------------------------------------------------- the recipe

export interface CopyRecipe {
  /** An existing path field to use, or undefined to make one. */
  field?: PathField;
  /** For a new field: the question the person sees, and the property it writes. */
  label: string;
  property: string;
  /** For a new field: the id of the page to put it on, or undefined for a new page. */
  pageId?: string;
  /** The title of a new page. */
  pageTitle: string;
  /** What the folder must hold (wildcards allowed). Empty: only that the folder exists. */
  contains: readonly string[];
  /** Where the content goes. */
  to: string;
  /** Messages and status, in the language of the project. */
  messages: { missing: string; notRight: string; status: string };
}

/** The ids the recipe needs: nothing here is fixed to one product. */
export interface RecipeResult {
  property: string;
  stepId: string;
}

/**
 * "Copy a folder the user chose" as one edit: the path field (on an existing page, or on a new page that only an install shows), its checks
 * (the folder exists, and it holds the named files) and the `copy` step that puts the content into the install folder before the product's own files.
 */
export function copyRecipe(recipe: CopyRecipe, raw: Record<string, unknown>): { builder: Builder; result: RecipeResult } {
  const pages = readPages(raw);
  const property = recipe.field?.id ?? recipe.property;
  const stepId = uniqueStepId("copy-folder", readSteps(raw).map((s) => s.id));
  const checks: Record<string, unknown>[] = [{ folderExists: true, message: recipe.messages.missing }];
  if (recipe.contains.length > 0) checks.push({ contains: [...recipe.contains], message: recipe.messages.notRight });
  const steps: Step[] = [];

  if (recipe.field) {
    // The field already exists: its checks are added to it.
    const at = [...recipe.field.path, "checks"];
    if (raw && readPageFields(raw).some((f) => f.id === recipe.field!.id && Array.isArray(getIn(raw, at)))) checks.forEach((c) => steps.push((d) => d.insertItem(at, c)));
    else steps.push((d) => d.set(at, checks));
  } else {
    const field = { id: property, type: "path", label: recipe.label, required: true, checks };
    const page = pages.find((p) => p.id === recipe.pageId);
    if (page) {
      const blocks = ["pages", page.index, "blocks"];
      steps.push((d) => (Array.isArray(page.raw.fields) && !Array.isArray(page.raw.blocks) ? d.insertItem(["pages", page.index, "fields"], field) : d.has(blocks) ? d.insertItem(blocks, { field }) : d.set(blocks, [{ field }])));
    } else {
      const id = uniquePageId(pages);
      steps.push((d) => d.insertItem(["pages"], { id, title: recipe.pageTitle, flow: "install", blocks: [{ field }] }));
    }
  }

  const step: Record<string, unknown> = {
    id: stepId,
    at: "beforeFiles",
    ...(recipe.field && !recipe.field.id ? {} : { when: property }),
    status: recipe.messages.status,
    copy: `[${property}]`,
    to: recipe.to,
  };
  steps.push(addItem(STEPS_PATH, step));
  return { builder: run(steps), result: { property, stepId } };
}

/** Whether a property name is free for a new field. */
export function propertyFree(raw: Record<string, unknown>, name: string): boolean {
  return !readPageFields(raw).some((f) => f.id === name) && !(raw.properties !== null && typeof raw.properties === "object" && name in (raw.properties as object));
}

/** Every id of a field that exists, for the suggestion of a property name. */
export function usedProperties(raw: Record<string, unknown>): string[] {
  return [...readPageFields(raw).map((f) => f.id), ...Object.keys(raw.properties !== null && typeof raw.properties === "object" ? (raw.properties as object) : {})];
}
