// Document edits the flow board makes. Same rules as actionEdits.ts: each returns a builder for `store.edit` (one user action, one undo),
// and they reuse the edits of the designer so the board and the designer always write the same YAML.
import { composeEdits, type TextEdit, type YamlDoc } from "../../doc/yamlDoc";
import { addRule, removeRule } from "./actionEdits";
import { whyThenNot } from "./actions";
import { gotoValueOf, modelOf, type BoardEdge } from "./board";
import { removeButton } from "./buttonEdits";
import { readPages, uniquePageId } from "./flow";

export type Builder = (doc: YamlDoc) => TextEdit[];

/** Why an arrow from one screen to another cannot be drawn, or undefined when it can. */
export type ConnectRefusal = "self" | "noGoto" | "noTarget";

export function canConnect(raw: Record<string, unknown>, from: string, to: string): ConnectRefusal | undefined {
  if (from === to) return "self";
  const pages = readPages(raw);
  const model = modelOf(from, raw, pages);
  // A page in the old shape (no blocks yet) is fine: addRule converts it to blocks first, as the designer does.
  if (!model || whyThenNot(model.screen, "goto") !== undefined) return "noGoto";
  return gotoValueOf(to, pages) === undefined ? "noTarget" : undefined;
}

/** An arrow drawn from one screen to another: "when Next is clicked here, go there" (a rule `{ on: next, goto }`). */
export function connectGoto(raw: Record<string, unknown>, from: string, to: string): Builder | undefined {
  if (canConnect(raw, from, to) !== undefined) return undefined;
  const pages = readPages(raw);
  const model = modelOf(from, raw, pages)!;
  return addRule(model, { on: "next", goto: gotoValueOf(to, pages)! });
}

/** Removes the rule or the custom footer button a jump arrow stands for. */
export function removeGoto(raw: Record<string, unknown>, edge: BoardEdge): Builder | undefined {
  if (edge.kind !== "goto" || !edge.path) return undefined;
  const model = modelOf(edge.from, raw, readPages(raw));
  const index = edge.path[edge.path.length - 1];
  if (!model || typeof index !== "number") return undefined;
  if (edge.source === "button") {
    const item = model.buttons.find((b) => b.index === index && !b.virtual);
    return item ? removeButton(model, item) : undefined;
  }
  return removeRule(model, index);
}

/** A new page at `index` of `pages:` (the board's "+" between two cards). Returns the edit and the index it lands at. */
export function insertPage(raw: Record<string, unknown>, index: number, seed: { title: string; text: string }): Builder {
  const pages = readPages(raw);
  const at = Math.max(0, Math.min(index, pages.length));
  return (d) => (d.has(["pages"]) ? d.insertItem(["pages"], { id: uniquePageId(pages), title: seed.title, blocks: [{ text: seed.text }] }, at) : d.set(["pages"], [{ id: uniquePageId(pages), title: seed.title, blocks: [{ text: seed.text }] }]));
}

/**
 * A branch at page `index`: the page is shown when `condition` holds, and a new page right after it when it does not.
 * The installer has no branch of its own: two pages with opposite conditions are exactly "one or the other".
 */
export function addBranch(raw: Record<string, unknown>, index: number, condition: string, seed: { title: string; text: string }): Builder | undefined {
  const pages = readPages(raw);
  const cond = condition.trim();
  if (!pages[index] || cond === "") return undefined;
  const other = { id: uniquePageId(pages), title: seed.title, when: `NOT (${cond})`, blocks: [{ text: seed.text }] };
  return (d) => composeEdits(d.text, [(x) => x.set(["pages", index, "when"], cond), (x) => x.insertItem(["pages"], other, index + 1)]);
}
