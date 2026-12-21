// The `appearance:` map of a block drawn as CSS: the colors of the theme names follow the replica's light / dark palette, a hex color is fixed.
import type { CSSProperties } from "react";
import { ptToPx, type Appearance } from "../../screens/experience/appearance";

const THEME_VAR: Record<string, string> = {
  accent: "var(--ir-accent)",
  text: "var(--ir-text)",
  dim: "var(--ir-text-dim)",
  success: "var(--ir-success)",
  warning: "var(--ir-warning)",
  danger: "var(--ir-error)",
};

/** A color of the contract as CSS: `#RRGGBB` as it is, a theme name as the custom property of the replica root. */
export const cssColor = (c: string): string => THEME_VAR[c] ?? c;

/** Text keys as CSS. */
export function textCss(a: Appearance): CSSProperties {
  const s: CSSProperties = {};
  if (a.size !== undefined) s.fontSize = `${Math.round(ptToPx(a.size) * 100) / 100}px`;
  if (a.weight !== undefined) s.fontWeight = a.weight === "bold" ? 700 : a.weight === "semibold" ? 600 : 400;
  if (a.italic) s.fontStyle = "italic";
  if (a.underline) s.textDecorationLine = "underline";
  if (a.color !== undefined) s.color = cssColor(a.color);
  return s;
}

/** Box keys as CSS (background, border, radius, padding). */
export function boxCss(a: Appearance): CSSProperties {
  const s: CSSProperties = {};
  if (a.background !== undefined) s.backgroundColor = cssColor(a.background);
  if (a.border !== undefined || a.borderWidth !== undefined) {
    // A width without a color uses the border color of the cards; a color without a width draws 1.
    s.borderStyle = (a.borderWidth ?? 1) === 0 ? "none" : "solid";
    s.borderWidth = a.borderWidth ?? 1;
    s.borderColor = a.border !== undefined ? cssColor(a.border) : "var(--ir-card-border)";
  }
  if (a.radius !== undefined) s.borderRadius = a.radius;
  if (a.padding !== undefined) s.padding = a.padding;
  return s;
}

/** Layout keys as CSS, for the element of the block in the flow column: width in percent of the column, space around it, alignment. */
export function layoutCss(a: Appearance): CSSProperties {
  const s: CSSProperties = {};
  if (a.width !== undefined) s.width = `${a.width}%`;
  if (a.spaceBefore !== undefined) s.marginTop = a.spaceBefore;
  if (a.spaceAfter !== undefined) s.marginBottom = a.spaceAfter;
  if (a.align !== undefined) {
    // `start` and `end` follow the reading direction: left to right in English, right to left in Hebrew.
    s.textAlign = a.align;
    // A block narrower than the column sits at that side of it; a full width block keeps its width and aligns what is inside.
    if (a.width !== undefined) s.alignSelf = a.align === "center" ? "center" : a.align === "end" ? "flex-end" : "flex-start";
  }
  return s;
}
