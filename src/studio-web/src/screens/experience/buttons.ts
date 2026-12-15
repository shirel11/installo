// Pure model of the footer buttons of docs/ui-blocks.md ("Buttons"): the default set of a screen, the written `buttons:` list, and what may be done with each item.
import { str } from "../../doc/model";
import type { BuiltIn } from "./flow";

export type Path = (string | number)[];

export type StdButton = "back" | "next" | "cancel";
export const STD_BUTTONS: readonly StdButton[] = ["back", "next", "cancel"];

export type ActionKind = "open" | "run" | "goto" | "copy";
export const ACTION_KINDS: readonly ActionKind[] = ["open", "run", "goto", "copy"];
/** The schema allows at most 11 items in `buttons`. */
export const MAX_BUTTONS = 11;
export const BUTTON_SIDES = ["start", "end"] as const;
export const BUTTON_STYLES = ["default", "primary", "link"] as const;

/** What decides which standard buttons a screen has by default (the flow position). */
export interface FooterContext {
  screen: BuiltIn | "custom";
  /** First page of the flow: no Back. Default: the welcome screen. */
  first?: boolean;
  /** Progress screen with no Cancel. */
  cancelVisible?: boolean;
}

const FINISH: readonly string[] = ["finish", "fail", "cancel"];

/** Standard buttons a screen shows when `buttons:` is absent, in visual order (leading side first). */
export function defaultStandard(ctx: FooterContext): StdButton[] {
  const kind = ctx.screen;
  const first = ctx.first ?? kind === "welcome";
  const out: StdButton[] = [];
  if (!first && kind !== "maint" && kind !== "progress" && !FINISH.includes(kind)) out.push("back");
  if (kind !== "maint" && kind !== "progress") out.push("next");
  if (!FINISH.includes(kind) && !(kind === "progress" && ctx.cancelVisible === false)) out.push("cancel");
  return out;
}

/** One item of the footer. Standard items have `std`; custom ones have an `id`. */
export interface ButtonItem {
  /** `buttons` path joined by dots (same scheme as block keys); stable while the list does not change. */
  key: string;
  path: Path;
  index: number;
  /** True while the list is only the default (nothing is written yet). */
  virtual: boolean;
  std?: StdButton;
  id: string;
  /** The text written in the document ("" when the default label applies). */
  text: string;
  hidden: boolean;
  actionKind?: ActionKind;
  side: "start" | "end";
  style: "default" | "primary" | "link";
  when: string;
  raw: Record<string, unknown>;
}

const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);

/** Which action key a custom button holds. */
export function actionKindOf(action: unknown): ActionKind | undefined {
  if (!isObj(action)) return undefined;
  return ACTION_KINDS.find((k) => k in action);
}

function readItem(raw: Record<string, unknown>, path: Path, index: number, virtual: boolean): ButtonItem {
  const std = STD_BUTTONS.find((b) => b === raw.button);
  const side = raw.side === "start" ? "start" : "end";
  const style = raw.style === "primary" || raw.style === "link" ? raw.style : "default";
  return {
    key: path.join("."),
    path,
    index,
    virtual,
    std,
    id: std ? std : str(raw.id),
    text: str(raw.text),
    hidden: raw.hidden === true,
    actionKind: std ? undefined : actionKindOf(raw.action),
    side,
    style,
    when: str(raw.when),
    raw,
  };
}

/** The footer of a screen: the written list, or the default set (marked virtual). */
export function readButtons(list: unknown, buttonsPath: Path, ctx: FooterContext): ButtonItem[] {
  if (Array.isArray(list)) {
    const out: ButtonItem[] = [];
    list.forEach((item, i) => {
      if (isObj(item)) out.push(readItem(item, [...buttonsPath, i], i, false));
    });
    return out;
  }
  return defaultStandard(ctx).map((b, i) => readItem({ button: b }, [...buttonsPath, i], i, true));
}

/** The `buttons:` value of the default footer of a screen. */
export function defaultButtonsValue(ctx: FooterContext): { button: StdButton }[] {
  return defaultStandard(ctx).map((button) => ({ button }));
}

export type ButtonWhyNot = "nextHidden" | "standardDelete" | "lastNext";

/** Why a standard `next` button may not be hidden: it is the only way forward. `undefined` when the item may be hidden. */
export function whyNotHide(item: ButtonItem): "nextHidden" | undefined {
  return item.std === "next" ? "nextHidden" : undefined;
}

/** Whether the item can be deleted: only custom buttons (standard ones are hidden instead). */
export function canDeleteButton(item: ButtonItem): boolean {
  return item.std === undefined;
}

/** Hand-written default ids: `help`, `help2`... that no button uses. */
export function nextButtonId(items: readonly ButtonItem[], base = "help"): string {
  const used = new Set(items.map((i) => i.id));
  if (!used.has(base)) return base;
  let n = 2;
  while (used.has(`${base}${n}`)) n++;
  return `${base}${n}`;
}

const ID = /^[a-z][a-z0-9_-]{0,31}$/;
/** Custom button ids are short lower case words (they name the button for `goto` and for the log). */
export function validButtonId(id: string): boolean {
  return ID.test(id);
}

/** A friendly one-line explanation of what a custom button does. */
export function actionSummary(raw: Record<string, unknown>): { kind: ActionKind; value: string } | undefined {
  const a = raw.action;
  const kind = actionKindOf(a);
  if (!kind || !isObj(a)) return undefined;
  return { kind, value: str(a[kind]) };
}
