// The palette of MakePalette() in src/Native/EmbeddedUi/Ui.cpp. These hard-coded colors are correct here: the replica is a picture of another application.
import type { CSSProperties } from "react";

interface Palette {
  bg: string;
  card: string;
  cardBorder: string;
  text: string;
  textDim: string;
  ctrl: string;
  ctrlBorder: string;
  footer: string;
  footerLine: string;
  disabled: string;
  error: string;
  success: string;
  warning: string;
  field: string;
}

export const LIGHT: Palette = {
  bg: "#F3F3F3",
  card: "#FBFBFB",
  cardBorder: "#E0E0E0",
  text: "#1A1A1A",
  textDim: "#5A5A5A",
  ctrl: "#FDFDFD",
  ctrlBorder: "#D1D1D1",
  footer: "#F0F0F0",
  footerLine: "#DCDCDC",
  disabled: "#A0A0A0",
  error: "#C42B1C",
  success: "#107C10",
  warning: "#9D5D00",
  field: "#FFFFFF",
};

export const DARK: Palette = {
  bg: "#202020",
  card: "#2B2B2B",
  cardBorder: "#3D3D3D",
  text: "#FFFFFF",
  textDim: "#C8C8C8",
  ctrl: "#343434",
  ctrlBorder: "#4B4B4B",
  footer: "#1C1C1C",
  footerLine: "#303030",
  disabled: "#7C7C7C",
  error: "#FF99A4",
  success: "#6CCB5F",
  warning: "#FCE100",
  field: "#333333",
};

export const DEFAULT_ACCENT = "#0067C0";
/** Accent used in dark mode when no accent is given (lightened variant of the default). */
export const DEFAULT_ACCENT_DARK = "#4CA3F0";

type Rgb = [number, number, number];

function parse(hex: string): Rgb | undefined {
  const m = /^#?([0-9a-f]{6})$/i.exec(hex.trim());
  if (!m) return undefined;
  const n = parseInt(m[1] ?? "0", 16);
  return [(n >> 16) & 255, (n >> 8) & 255, n & 255];
}

const toHex = (c: Rgb) => `#${c.map((x) => Math.round(Math.min(255, Math.max(0, x))).toString(16).padStart(2, "0")).join("").toUpperCase()}`;

function luminance([r, g, b]: Rgb): number {
  const f = (x: number) => {
    const s = x / 255;
    return s <= 0.03928 ? s / 12.92 : Math.pow((s + 0.055) / 1.055, 2.4);
  };
  return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b);
}

const contrast = (a: number, b: number) => (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05);

/** Accent after the adjustment MakePalette does: too bright accents darken in light mode, too dark ones lighten in dark mode. Plus the text color on it. */
export function resolveAccent(accent: string | undefined, dark: boolean): { accent: string; accentText: string } {
  let c = parse(accent ?? (dark ? DEFAULT_ACCENT_DARK : DEFAULT_ACCENT)) ?? parse(DEFAULT_ACCENT)!;
  if (dark) {
    for (let i = 0; i < 40 && luminance(c) < 0.12 && c[0] + c[1] + c[2] < 2.7 * 255; i++) c = c.map((x) => Math.min(255, x + 0.08 * 255)) as Rgb;
  } else {
    for (let i = 0; i < 40 && luminance(c) > 0.35; i++) c = c.map((x) => x * 0.9) as Rgb;
  }
  const l = luminance(c);
  const accentText = contrast(l, 1) >= contrast(l, luminance([16, 16, 16])) ? "#FFFFFF" : "#101010";
  return { accent: toHex(c), accentText };
}

/** CSS custom properties of the replica root. */
export function paletteVars(dark: boolean, accent?: string): CSSProperties {
  const p = dark ? DARK : LIGHT;
  const a = resolveAccent(accent, dark);
  return {
    "--ir-bg": p.bg,
    "--ir-card": p.card,
    "--ir-card-border": p.cardBorder,
    "--ir-text": p.text,
    "--ir-text-dim": p.textDim,
    "--ir-ctrl": p.ctrl,
    "--ir-ctrl-border": p.ctrlBorder,
    "--ir-footer": p.footer,
    "--ir-footer-line": p.footerLine,
    "--ir-disabled": p.disabled,
    "--ir-error": p.error,
    "--ir-success": p.success,
    "--ir-warning": p.warning,
    "--ir-field": p.field,
    "--ir-accent": a.accent,
    "--ir-accent-text": a.accentText,
    "--ir-status-glyph": dark ? "#101010" : "#FFFFFF",
  } as CSSProperties;
}
