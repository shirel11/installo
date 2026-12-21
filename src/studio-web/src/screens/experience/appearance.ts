// Pure model of the `appearance:` map of a block (docs/ui-blocks.md): which keys apply to which kind, their ranges, and the colors.
// The YAML shape is the contract of the installer; a key that does not apply to the kind of a block is a parse error there.
import { str } from "../../doc/model";
import type { BlockNode, Path } from "./blocks";

export const TEXT_KEYS = ["size", "weight", "italic", "underline", "color"] as const;
export const BOX_KEYS = ["background", "border", "borderWidth", "radius", "padding"] as const;
export const LAYOUT_KEYS = ["align", "width", "spaceBefore", "spaceAfter"] as const;
export type AppearanceKey = (typeof TEXT_KEYS)[number] | (typeof BOX_KEYS)[number] | (typeof LAYOUT_KEYS)[number];

export const WEIGHTS = ["normal", "semibold", "bold"] as const;
export const ALIGNS = ["start", "center", "end"] as const;
export const THEME_COLORS = ["accent", "text", "dim", "success", "warning", "danger"] as const;
export type ThemeColor = (typeof THEME_COLORS)[number];

/** Ranges of the numeric keys (inclusive). */
export const RANGES: Record<"size" | "borderWidth" | "radius" | "padding" | "width" | "spaceBefore" | "spaceAfter", { min: number; max: number }> = {
  size: { min: 8, max: 48 },
  borderWidth: { min: 0, max: 4 },
  radius: { min: 0, max: 24 },
  padding: { min: 0, max: 32 },
  width: { min: 10, max: 100 },
  spaceBefore: { min: 0, max: 64 },
  spaceAfter: { min: 0, max: 64 },
};

/** The keys the Appearance section shows for a block, by group. A divider's color is the key `color` of the text group (a line has no text). */
export interface Applicable {
  text: readonly AppearanceKey[];
  box: readonly AppearanceKey[];
  layout: readonly AppearanceKey[];
}

const SPACING = ["spaceBefore", "spaceAfter"] as const;
const NONE: readonly AppearanceKey[] = [];

/** Parts that carry text; the other parts take spacing only. */
const TEXT_PARTS: readonly string[] = ["title", "subtitle", "hint", "upgradeNotice", "resultMessage", "progressStatus"];

/** What applies to a block: the table "Which keys apply" of the contract. `undefined` for a block that takes no appearance (the test button). */
export function applicableTo(node: Pick<BlockNode, "kind" | "part">): Applicable | undefined {
  switch (node.kind) {
    case "text":
    case "link":
    case "list":
    case "callout":
      return { text: TEXT_KEYS, box: BOX_KEYS, layout: LAYOUT_KEYS };
    case "button":
      return { text: TEXT_KEYS, box: ["background", "border", "borderWidth", "radius"], layout: LAYOUT_KEYS };
    case "field":
      return { text: TEXT_KEYS, box: NONE, layout: ["width", ...SPACING] };
    case "image":
      return { text: NONE, box: ["border", "borderWidth", "radius"], layout: ["align", ...SPACING] };
    case "group":
      return { text: TEXT_KEYS, box: BOX_KEYS, layout: ["width", ...SPACING] };
    case "columns":
    case "spacer":
      return { text: NONE, box: NONE, layout: SPACING };
    case "divider":
      return { text: ["color"], box: NONE, layout: SPACING };
    case "part":
      return TEXT_PARTS.includes(node.part ?? "") ? { text: TEXT_KEYS, box: NONE, layout: ["align", ...SPACING] } : { text: NONE, box: NONE, layout: SPACING };
    case "action":
      return undefined;
  }
}

/** The appearance of a block as written (only well formed values). */
export interface Appearance {
  size?: number;
  weight?: (typeof WEIGHTS)[number];
  italic?: boolean;
  underline?: boolean;
  color?: string;
  background?: string;
  border?: string;
  borderWidth?: number;
  radius?: number;
  padding?: number;
  align?: (typeof ALIGNS)[number];
  width?: number;
  spaceBefore?: number;
  spaceAfter?: number;
}

const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);

/** Where the `appearance:` map of a block is written: on the block map, or (for a field) in the field map next to its `when`. */
export function appearancePath(node: Pick<BlockNode, "dataPath">): Path | undefined {
  return node.dataPath === undefined ? undefined : [...node.dataPath, "appearance"];
}

/** The `appearance` map in the data of a block, wherever it is. */
export function rawAppearance(node: Pick<BlockNode, "kind" | "raw">): Record<string, unknown> {
  const holder = node.kind === "field" ? (isObj(node.raw.field) ? node.raw.field : {}) : node.raw;
  return isObj(holder.appearance) ? holder.appearance : {};
}

export const isHex = (v: string): boolean => /^#[0-9a-fA-F]{6}$/.test(v);
export const isThemeColor = (v: string): v is ThemeColor => (THEME_COLORS as readonly string[]).includes(v);
const isColor = (v: unknown): v is string => typeof v === "string" && (isHex(v) || isThemeColor(v));

function num(v: unknown, key: keyof typeof RANGES): number | undefined {
  const { min, max } = RANGES[key];
  return typeof v === "number" && Number.isFinite(v) && v >= min && v <= max ? v : undefined;
}

/** Forgiving read: a value that is out of range or of the wrong type is ignored (the build reports it). */
export function readAppearance(raw: Record<string, unknown>): Appearance {
  const out: Appearance = {};
  const size = num(raw.size, "size");
  if (size !== undefined) out.size = size;
  if ((WEIGHTS as readonly unknown[]).includes(raw.weight)) out.weight = raw.weight as Appearance["weight"];
  if (typeof raw.italic === "boolean") out.italic = raw.italic;
  if (typeof raw.underline === "boolean") out.underline = raw.underline;
  if (isColor(raw.color)) out.color = raw.color;
  if (isColor(raw.background)) out.background = raw.background;
  if (isColor(raw.border)) out.border = raw.border;
  for (const k of ["borderWidth", "radius", "padding", "width", "spaceBefore", "spaceAfter"] as const) {
    const v = num(raw[k], k);
    if (v !== undefined) out[k] = v;
  }
  if ((ALIGNS as readonly unknown[]).includes(raw.align)) out.align = raw.align as Appearance["align"];
  return out;
}

export const appearanceOf = (node: Pick<BlockNode, "kind" | "raw">): Appearance => readAppearance(rawAppearance(node));

/** Number of keys written, whatever their value. */
export const appearanceCount = (node: Pick<BlockNode, "kind" | "raw">): number => Object.keys(rawAppearance(node)).length;

/** Default text size, in points, of the text a block shows before `appearance.size` (the replica draws 14 px body text, 1 pt = 4/3 px). */
export function defaultSize(node: Pick<BlockNode, "kind" | "raw" | "part">): number {
  const px = (() => {
    switch (node.kind) {
      case "text":
        return str(node.raw.style) === "heading" ? 18 : str(node.raw.style) === "note" ? 12 : 14;
      case "field":
        return 13;
      case "part":
        return node.part === "title" ? 22 : node.part === "subtitle" ? 13 : node.part === "hint" ? 13 : node.part === "progressStatus" ? 13 : 14;
      default:
        return 14;
    }
  })();
  return Math.round(((px * 3) / 4) * 10) / 10;
}

/** The pt to px factor of the replica (96 dpi). */
export const ptToPx = (pt: number): number => (pt * 4) / 3;
