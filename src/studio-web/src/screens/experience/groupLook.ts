// Looks of a `group` block. The native default is a framed card (a border, a radius, a padding of 12). The ready screen's summary is not a card but rows of
// a dim caption over a semi-bold value; "plain" writes the same look with the ordinary `appearance` keys, so the native UI draws it like any other block
// (docs/ui-blocks.md: summary caption 9 pt dim, value 11.25 pt semi-bold). Nothing here is special to the installer.
import { composeEdits } from "../../doc/yamlDoc";
import { appearanceOf, rawAppearance, type AppearanceKey } from "./appearance";
import { setAppearance, type Builder } from "./appearanceEdits";
import type { BlockNode } from "./blocks";

export type GroupLook = "card" | "plain" | "custom";

/** The appearance of the heading and the box of a plain group: no frame, no padding, a dim 9 pt caption like the label of a summary row. */
export const PLAIN_GROUP: Readonly<Record<string, string | number>> = { borderWidth: 0, padding: 0, size: 9, weight: "normal", color: "dim" };
/** The appearance of a text inside a plain group: the value of a summary row (11.25 pt, semi-bold). */
export const PLAIN_VALUE: Readonly<Record<string, string | number>> = { size: 11.25, weight: "semibold" };

/** Box keys a card does not write: the group looks like a card while none of them is set. */
const BOX: readonly AppearanceKey[] = ["border", "borderWidth", "background", "radius", "padding"];

/** Which look the group has: a card (no box key written), plain (no border, no padding, no background), or something of its own. */
export function groupLookOf(node: Pick<BlockNode, "kind" | "raw">): GroupLook {
  const raw = rawAppearance(node);
  if (!BOX.some((k) => k in raw)) return "card";
  const a = appearanceOf(node);
  return a.borderWidth === 0 && a.padding === 0 && a.background === undefined ? "plain" : "custom";
}

/** The text blocks directly inside the group: they are what the plain look styles as values. */
const valueTexts = (node: BlockNode): BlockNode[] => node.children.filter((c) => c.kind === "text" && c.dataPath !== undefined && !c.virtual);

/** Writes a look as one edit (one undo): the group's own keys, and the size and weight of the texts inside it. A key the person set to something else is left alone when going back to a card. */
export function setGroupLook(node: BlockNode, look: "card" | "plain"): Builder {
  const steps: Builder[] = [];
  if (look === "plain") {
    for (const k of ["border", "background", "radius"] as const) steps.push(setAppearance(node, k, undefined));
    for (const [k, v] of Object.entries(PLAIN_GROUP)) steps.push(setAppearance(node, k as AppearanceKey, v));
    for (const child of valueTexts(node)) for (const [k, v] of Object.entries(PLAIN_VALUE)) if (!(k in rawAppearance(child))) steps.push(setAppearance(child, k as AppearanceKey, v));
  } else {
    for (const k of BOX) steps.push(setAppearance(node, k, undefined));
    for (const [k, v] of Object.entries(PLAIN_GROUP)) if (!BOX.includes(k as AppearanceKey) && rawAppearance(node)[k] === v) steps.push(setAppearance(node, k as AppearanceKey, undefined));
    for (const child of valueTexts(node)) for (const [k, v] of Object.entries(PLAIN_VALUE)) if (rawAppearance(child)[k] === v) steps.push(setAppearance(child, k as AppearanceKey, undefined));
  }
  return (d) => composeEdits(d.text, steps);
}
