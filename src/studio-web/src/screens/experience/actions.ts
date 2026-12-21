// Pure model of the screen actions (`actions:` of a screen or page): the rules a screen holds, what each screen allows, and the default rule a quick button adds.
// The YAML shape is the contract of the installer: `{ on, target?, when?, <one action key> }`.
import { str } from "../../doc/model";
import { flatten, type BlockNode, type Path, type ScreenModel } from "./blocks";
import { readPages } from "./flow";

export const TRIGGERS = ["enter", "next", "change", "click"] as const;
export type Trigger = (typeof TRIGGERS)[number];

/** The action keys of a rule: exactly one of them is written. */
export const RULE_KEYS = ["open", "run", "goto", "copy", "set", "message"] as const;
export type RuleKey = (typeof RULE_KEYS)[number];

/** What a person picks under "Then". `link` and `file` are both the `open` key (an https address, or an installed file). */
export const THEN_KINDS = ["link", "file", "run", "goto", "set", "message", "copy"] as const;
export type ThenKind = (typeof THEN_KINDS)[number];

/** Keys that belong to an action beside its main key (they go away with it). */
export const RULE_EXTRA_KEYS = ["args", "wait", "value", "title", "kind"] as const;

/** The messages of a `message` action. */
export const MESSAGE_KINDS = ["info", "warning", "error"] as const;

/** The screens that take no actions at all: the progress screen runs while setup works, and nobody can click. */
export function screenAcceptsActions(screen: ScreenModel["screen"]): boolean {
  return screen !== "progress";
}

/** The triggers a screen offers without a target. `next` is not valid on the maintenance screen (Repair and Remove are its buttons). */
export function triggersOf(screen: ScreenModel["screen"]): Trigger[] {
  return screen === "maint" ? ["enter"] : ["enter", "next"];
}

/** The screens that cannot jump to another screen (the flow is over, or there is no Next). */
const NO_GOTO: readonly string[] = ["finish", "fail", "cancel", "maint", "progress"];

/**
 * Why an action kind is not available on a screen, or `undefined`. For `file` it says why the INSTALLED-FILE source is not (the install folder is only
 * there after a successful install); a file carried in the installer opens on every screen, so "Open a file" itself is always offered.
 */
export function whyThenNot(screen: ScreenModel["screen"], kind: ThenKind): "openFile" | "goto" | undefined {
  if (kind === "file" && screen !== "finish") return "openFile";
  if (kind === "goto" && NO_GOTO.includes(screen)) return "goto";
  return undefined;
}

/** The label key of the `next` trigger: it reads like the main button of the screen. */
export function nextLabelKey(screen: ScreenModel["screen"]): "next" | "finish" | "install" {
  return screen === "finish" || screen === "fail" || screen === "cancel" ? "finish" : screen === "ready" ? "install" : "next";
}

export interface Rule {
  index: number;
  /** Where the rule is in the document: `<screen>.actions.<index>`. */
  path: Path;
  on: string;
  target: string;
  when: string;
  /** The action key the rule holds, when it has one. */
  key: RuleKey | undefined;
  raw: Record<string, unknown>;
}

const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);

/** Path of the `actions:` list of a screen. */
export const actionsPath = (model: ScreenModel): Path => [...model.base, "actions"];

function getIn(raw: unknown, path: Path): unknown {
  let cur: unknown = raw;
  for (const seg of path) {
    if (cur === null || typeof cur !== "object") return undefined;
    cur = (cur as Record<string | number, unknown>)[seg];
  }
  return cur;
}

/** Reads one `actions:` list. Items that are not maps are skipped. */
export function readRuleList(list: unknown, listPath: Path): Rule[] {
  const out: Rule[] = [];
  (Array.isArray(list) ? list : []).forEach((item, index) => {
    if (!isObj(item)) return;
    out.push({ index, path: [...listPath, index], on: str(item.on), target: str(item.target), when: str(item.when), key: RULE_KEYS.find((k) => k in item), raw: item });
  });
  return out;
}

/**
 * The rules of the screen. A custom page that still has the old `fields:` and `actions:` lists (test buttons) has no rules:
 * its `actions:` are the test buttons, until the page is converted to blocks.
 */
export function readRules(model: ScreenModel, raw: Record<string, unknown>): Rule[] {
  if (model.shape === "legacy") return [];
  return readRuleList(getIn(raw, actionsPath(model)), actionsPath(model));
}

/** The kind a person sees for a rule. An `open` with something that is not an https address is a file (an empty one too: it is the file source that is still to be chosen). */
export function thenKindOf(rule: Rule, screen: ScreenModel["screen"]): ThenKind | undefined {
  switch (rule.key) {
    case undefined:
      return undefined;
    case "open": {
      const v = str(rule.raw.open);
      return /^https?:\/\//i.test(v) ? "link" : "file";
    }
    default:
      return rule.key;
  }
}

/** The scalar that every action kind starts with: `link` has a sample address, goto the first screen; the others wait for the person. */
export function actionBody(kind: ThenKind, firstScreen = ""): Record<string, unknown> {
  switch (kind) {
    case "link":
      return { open: "https://example.com" };
    case "file":
      return { open: "" };
    case "run":
      return { run: "" };
    case "goto":
      return { goto: firstScreen };
    case "set":
      return { set: "" };
    case "message":
      return { message: "" };
    case "copy":
      return { copy: "" };
  }
}

/** The screens a `goto` may name: the custom pages, then the standard screens that can be jumped to (the same list as the footer button). */
export function gotoScreens(raw: Record<string, unknown>): string[] {
  const pages = readPages(raw).map((p) => p.id).filter((x) => x !== "");
  return [...pages, "welcome", "license", "folder", "features", "ready"];
}

// ------------------------------------------------------------------ elements of the screen

/** An element of the screen that rules refer to. */
export type ElementRef = { kind: "field"; id: string } | { kind: "link" | "button"; id: string };

/** Blocks a click rule can target. */
export const CLICKABLE: readonly BlockNode["kind"][] = ["link", "button"];

/** The element a block is for rules, or `undefined` (a block that rules do not refer to, or one with no id yet). */
export function elementOf(node: BlockNode): ElementRef | undefined {
  if (node.kind === "field") return node.field && node.field.id !== "" ? { kind: "field", id: node.field.id } : undefined;
  if (node.kind === "link" || node.kind === "button") {
    const id = str(node.raw.id);
    return id === "" ? undefined : { kind: node.kind, id };
  }
  return undefined;
}

const escapeRe = (s: string) => s.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");

/** True when a condition text reads the property. */
export function readsProperty(when: string, id: string): boolean {
  return when !== "" && new RegExp(`(^|[^A-Za-z0-9_.])${escapeRe(id)}($|[^A-Za-z0-9_.])`).test(when);
}

/** The rules that involve an element: its own `change` or `click` rules, and (for a field) the rules whose condition reads it. */
export function rulesOfElement(rules: readonly Rule[], el: ElementRef): Rule[] {
  return rules.filter((r) => {
    if (el.kind === "field") return (r.on === "change" && r.target === el.id) || readsProperty(r.when, el.id);
    return r.on === "click" && r.target === el.id;
  });
}

/** Every block of the screen with the number of rules that involve it (blocks with none are left out). */
export function ruleCounts(model: ScreenModel, rules: readonly Rule[]): { node: BlockNode; count: number }[] {
  if (rules.length === 0) return [];
  const out: { node: BlockNode; count: number }[] = [];
  for (const node of flatten(model)) {
    const el = elementOf(node);
    const count = el ? rulesOfElement(rules, el).length : 0;
    if (count > 0) out.push({ node, count });
  }
  return out;
}

/** Blocks with an id that a rule can name: the fields (`change`) and the clickable blocks (`click`). */
export function fieldNodes(model: ScreenModel): BlockNode[] {
  return flatten(model).filter((n) => n.kind === "field" && n.field && n.field.id !== "");
}
export function clickableNodes(model: ScreenModel): BlockNode[] {
  return flatten(model).filter((n) => CLICKABLE.includes(n.kind) && n.dataPath !== undefined && !n.virtual);
}

/** Ids the blocks and footer buttons of the screen use (a block id is unique within its screen). */
export function usedBlockIds(model: ScreenModel): Set<string> {
  const ids = new Set<string>();
  for (const n of flatten(model)) {
    const id = n.kind === "field" ? n.field?.id : str(n.raw.id);
    if (id) ids.add(id);
  }
  for (const b of model.buttons) if (b.id) ids.add(b.id);
  return ids;
}

/** `link-1`, `link-2`...: the first of kind + number that nothing on the screen uses. */
export function nextBlockId(model: ScreenModel, kind: string): string {
  const used = usedBlockIds(model);
  let n = 1;
  while (used.has(`${kind}-${n}`)) n++;
  return `${kind}-${n}`;
}

/** Ids that the rules of the screen name as `change` or `click` targets inside the block (the block itself and what it holds). */
export function targetIdsOf(node: BlockNode): string[] {
  return flatten({ nodes: [node] } as ScreenModel)
    .map((n) => elementOf(n)?.id)
    .filter((x): x is string => x !== undefined);
}

/** The rules that name any of the ids as their target. */
export function rulesTargeting(rules: readonly Rule[], ids: readonly string[]): Rule[] {
  return rules.filter((r) => (r.on === "change" || r.on === "click") && ids.includes(r.target));
}

// ------------------------------------------------------------------ the default rule of a quick button

/** The condition "<field> is ticked" for a check box, "<field> is not empty" for anything else. */
export function defaultCondition(field: { id: string; type: string }): string {
  return field.type === "checkbox" ? `${field.id} = "1"` : field.id;
}

export interface NewRule {
  rule: Record<string, unknown>;
  /** A link block that has no id yet: the id is written on it in the same edit. */
  idFor?: { node: BlockNode; id: string };
}

/**
 * The rule a quick button adds. A selected check box on the finish screen reads its value when Finish is clicked; elsewhere the check box
 * is the trigger (`change`) with the condition "is ticked". A selected link is the `click` target. A screen (nothing selected) starts with `next`
 * (`enter` where there is no Next).
 */
export function newRule(model: ScreenModel, raw: Record<string, unknown>, kind: ThenKind, element?: BlockNode): NewRule {
  const body = actionBody(kind, gotoScreens(raw)[0] ?? "");
  const screen = model.screen;
  const rule: Record<string, unknown> = {};
  let idFor: NewRule["idFor"];
  if (element?.kind === "field" && element.field && element.field.id !== "") {
    const f = element.field;
    if (f.type === "checkbox" && screen === "finish" && triggersOf(screen).includes("next")) rule.on = "next";
    else {
      rule.on = "change";
      rule.target = f.id;
    }
    if (f.type === "checkbox") rule.when = defaultCondition(f);
  } else if (element && CLICKABLE.includes(element.kind) && element.dataPath !== undefined) {
    const existing = str(element.raw.id);
    const id = existing !== "" ? existing : nextBlockId(model, element.kind);
    if (existing === "") idFor = { node: element, id };
    rule.on = "click";
    rule.target = id;
  } else {
    rule.on = triggersOf(screen).includes("next") ? "next" : "enter";
  }
  return { rule: { ...rule, ...body }, idFor };
}

/** The key order of a rule written by the designer. */
const ORDER = ["on", "target", "when"] as const;

/** A rule map with a new trigger and target; every other key (the condition and the action) stays. */
export function withTrigger(raw: Record<string, unknown>, on: Trigger, target: string): Record<string, unknown> {
  const out: Record<string, unknown> = { on };
  if (on === "change" || on === "click") out.target = target;
  if (raw.when !== undefined) out.when = raw.when;
  for (const [k, v] of Object.entries(raw)) if (!(ORDER as readonly string[]).includes(k)) out[k] = v;
  return out;
}

/** A rule map with another action: the trigger, target and condition stay, the old action and its extra keys go. */
export function withAction(raw: Record<string, unknown>, body: Record<string, unknown>): Record<string, unknown> {
  const out: Record<string, unknown> = {};
  for (const k of ORDER) if (raw[k] !== undefined) out[k] = raw[k];
  return { ...out, ...body };
}
