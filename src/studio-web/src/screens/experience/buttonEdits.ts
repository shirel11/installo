// Document edits of the footer buttons. Same rules as blockEdits.ts: one user action is one composed edit (one undo), and the first edit
// writes the default button list so that the others have something to change.
import { composeEdits, type TextEdit, type YamlDoc } from "../../doc/yamlDoc";
import { defaultButtonsValue, type ButtonItem, type FooterContext } from "./buttons";
import type { ScreenModel, Path } from "./blocks";

export type Builder = (doc: YamlDoc) => TextEdit[];
type Step = (doc: YamlDoc) => TextEdit[];

const ctxOf = (model: ScreenModel): FooterContext => ({ screen: model.screen });

/** Steps that write the default list when the screen has no `buttons:` yet. */
function materialize(model: ScreenModel): Step[] {
  if (model.buttons.some((b) => !b.virtual)) return [];
  const list = defaultButtonsValue(ctxOf(model));
  // A screen with no buttons by default (nothing to list) keeps an absent list until the first button is added.
  return list.length === 0 ? [] : [(d) => d.set(model.buttonsPath, list)];
}

const run = (steps: Step[]): Builder => (d) => composeEdits(d.text, steps);

/** Moves the button at `from` so that it ends up at index `to` of the list. */
export function moveButton(model: ScreenModel, from: number, to: number): Builder {
  if (from === to) return () => [];
  return run([...materialize(model), (d) => d.moveItem(model.buttonsPath, from, to)]);
}

/** Sets the side of a custom button. `end` is what a button has without one, so it takes the key out. */
export function setButtonSide(model: ScreenModel, item: ButtonItem, side: "start" | "end"): Builder {
  const path: Path = [...model.buttonsPath, item.index, "side"];
  return run([...materialize(model), (d) => (side === "end" ? (d.has(path) ? d.remove(path) : []) : d.set(path, side))]);
}

/** Moves a custom button to index `to` of the list and to a side of the footer, as one edit. */
export function moveButtonToSide(model: ScreenModel, from: number, to: number, side: "start" | "end"): Builder {
  const sidePath = (i: number): Path => [...model.buttonsPath, i, "side"];
  return run([
    ...materialize(model),
    (d) => (from === to ? [] : d.moveItem(model.buttonsPath, from, to)),
    (d) => (side === "end" ? (d.has(sidePath(to)) ? d.remove(sidePath(to)) : []) : d.set(sidePath(to), side)),
  ]);
}

/** Changes the text of a button; empty goes back to the default label of a standard button. */
export function setButtonText(model: ScreenModel, item: ButtonItem, text: string): Builder {
  const path: Path = [...model.buttonsPath, item.index, "text"];
  return run([
    ...materialize(model),
    (d) => (text === "" && item.std ? (d.has(path) ? d.remove(path) : []) : d.set(path, text)),
  ]);
}

/** Hides or shows a standard button. */
export function setButtonHidden(model: ScreenModel, item: ButtonItem, hidden: boolean): Builder {
  const path: Path = [...model.buttonsPath, item.index, "hidden"];
  return run([...materialize(model), (d) => (hidden ? d.set(path, true) : d.has(path) ? d.remove(path) : [])]);
}

/** Adds a custom button at `index` (the end of the list by default). */
export function addButton(model: ScreenModel, value: Record<string, unknown>, index?: number): Builder {
  const at = index ?? model.buttons.length;
  return run([...materialize(model), (d) => (d.has(model.buttonsPath) ? d.insertItem(model.buttonsPath, value, at) : d.set(model.buttonsPath, [value]))]);
}

/** Removes a custom button. */
export function removeButton(model: ScreenModel, item: ButtonItem): Builder {
  return run([...materialize(model), (d) => d.removeItem(model.buttonsPath, item.index, false)]);
}

/** Back to the default footer: the `buttons:` list goes away. */
export function resetButtons(model: ScreenModel): Builder {
  return (d) => (d.has(model.buttonsPath) ? d.remove(model.buttonsPath) : []);
}

/** The key (path joined by dots) a button has after it moved to `to`. */
export const buttonKey = (model: ScreenModel, index: number): string => [...model.buttonsPath, index].join(".");
