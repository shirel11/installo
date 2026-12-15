import { createDOMRenderer, teamsHighContrastTheme, webDarkTheme, webLightTheme, type GriffelRenderer, type Theme } from "@fluentui/react-components";
import type { HostTheme } from "../host/protocol";

/**
 * The 24 `--installo-*` variables the host sends (and injects as a static :root style).
 * Any of them may be missing: the Fluent defaults of the theme kind are used then. No other names are required.
 *
 *   --installo-accent --installo-accent-fg --installo-accent-hover --installo-bg --installo-bg-raised
 *   --installo-bg-subtle --installo-border --installo-danger --installo-fg --installo-focus
 *   --installo-font-family --installo-font-mono --installo-font-size --installo-hover --installo-info
 *   --installo-input-bg --installo-input-border --installo-input-fg --installo-link --installo-muted
 *   --installo-selection --installo-selection-fg --installo-success --installo-warning
 */
export const INSTALLO_VARS = [
  "--installo-accent", "--installo-accent-fg", "--installo-accent-hover", "--installo-bg", "--installo-bg-raised",
  "--installo-bg-subtle", "--installo-border", "--installo-danger", "--installo-fg", "--installo-focus",
  "--installo-font-family", "--installo-font-mono", "--installo-font-size", "--installo-hover", "--installo-info",
  "--installo-input-bg", "--installo-input-border", "--installo-input-fg", "--installo-link", "--installo-muted",
  "--installo-selection", "--installo-selection-fg", "--installo-success", "--installo-warning",
] as const;

/** Variable to the Fluent tokens it drives. */
const VAR_TO_TOKENS: Record<string, (keyof Theme)[]> = {
  "--installo-bg": ["colorNeutralBackground1", "colorNeutralBackground1Hover", "colorNeutralBackground1Pressed"],
  "--installo-bg-raised": ["colorNeutralBackground2", "colorNeutralBackground4"],
  "--installo-bg-subtle": ["colorNeutralBackground3", "colorSubtleBackground"],
  "--installo-hover": ["colorSubtleBackgroundHover", "colorNeutralBackground2Hover"],
  "--installo-fg": ["colorNeutralForeground1", "colorNeutralForeground1Hover", "colorNeutralForeground1Pressed"],
  "--installo-muted": ["colorNeutralForeground2", "colorNeutralForeground3"],
  "--installo-border": ["colorNeutralStroke1", "colorNeutralStroke2"],
  "--installo-input-bg": ["colorNeutralBackground1"],
  "--installo-input-border": ["colorNeutralStrokeAccessible"],
  "--installo-accent": ["colorBrandBackground", "colorCompoundBrandStroke", "colorBrandStroke1"],
  "--installo-accent-hover": ["colorBrandBackgroundHover", "colorBrandBackgroundPressed"],
  "--installo-accent-fg": ["colorNeutralForegroundOnBrand"],
  "--installo-link": ["colorBrandForegroundLink", "colorBrandForeground1"],
  "--installo-focus": ["colorStrokeFocus2"],
  "--installo-selection": ["colorSubtleBackgroundSelected", "colorNeutralBackground1Selected"],
  "--installo-danger": ["colorPaletteRedForeground1", "colorStatusDangerForeground1"],
  "--installo-warning": ["colorPaletteDarkOrangeForeground1", "colorStatusWarningForeground1"],
  "--installo-success": ["colorPaletteGreenForeground1", "colorStatusSuccessForeground1"],
  "--installo-info": ["colorBrandForeground2"],
};

/** Defaults for the non-color variables, written to the root when the host sends none. */
export const THEME_DEFAULT_VARS: Record<string, string> = {
  "--installo-font-family": '"Segoe UI Variable", "Segoe UI", system-ui, sans-serif',
  "--installo-font-mono": '"Cascadia Code", Consolas, monospace',
  "--installo-font-size": "13px",
};

/** "#rgb" or "#rrggbb" to [r, g, b] (0 to 255), or undefined for any other color text. */
function rgb(color: unknown): [number, number, number] | undefined {
  if (typeof color !== "string") return undefined;
  const m = /^#([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(color.trim());
  if (!m) return undefined;
  const h = m[1]!.length === 3 ? m[1]!.replace(/./g, (c) => c + c) : m[1]!;
  return [parseInt(h.slice(0, 2), 16), parseInt(h.slice(2, 4), 16), parseInt(h.slice(4, 6), 16)];
}

const luminance = ([r, g, b]: [number, number, number]): number => {
  const c = [r, g, b].map((v) => {
    const x = v / 255;
    return x <= 0.03928 ? x / 12.92 : ((x + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * c[0]! + 0.7152 * c[1]! + 0.0722 * c[2]!;
};

/** WCAG contrast ratio of two colors, or undefined when one of them is not a hex color. */
export function contrastRatio(a: unknown, b: unknown): number | undefined {
  const x = rgb(a);
  const y = rgb(b);
  if (!x || !y) return undefined;
  const [hi, lo] = [luminance(x), luminance(y)].sort((p, q) => q - p);
  return (hi! + 0.05) / (lo! + 0.05);
}

const hex = (c: [number, number, number]): string => "#" + c.map((v) => Math.round(v).toString(16).padStart(2, "0")).join("");
const mixWith = (c: [number, number, number], to: number, amount: number): string => hex(c.map((v) => v + (to - v) * amount) as [number, number, number]);

/**
 * Text on a brand colored button must be readable on the button in every state. When the foreground the theme has (the host's
 * `--installo-accent-fg`, or Fluent's white) is below 4.5:1 on the accent (and on its hover and pressed colors, when the host sent them),
 * black or white is used instead, whichever reads better: a light accent such as the dark theme blue gets dark text.
 * A host accent without hover colors gets hover and pressed colors derived from it, so all states stay readable.
 */
function readableOnBrand(theme: Record<string, unknown>, host: HostTheme): void {
  const accent = rgb(theme.colorBrandBackground);
  if (!accent) return;
  const hostHover = typeof host.vars["--installo-accent-hover"] === "string" && host.vars["--installo-accent-hover"].length > 0;
  const hostAccent = typeof host.vars["--installo-accent"] === "string" && host.vars["--installo-accent"].length > 0;
  const states = (): unknown[] => (hostAccent && !hostHover ? [theme.colorBrandBackground] : [theme.colorBrandBackground, theme.colorBrandBackgroundHover, theme.colorBrandBackgroundPressed]);
  const worst = (fg: unknown): number => Math.min(...states().map((bg) => contrastRatio(fg, bg) ?? 21));
  const current = theme.colorNeutralForegroundOnBrand;
  if (rgb(current) && worst(current) < 4.5) theme.colorNeutralForegroundOnBrand = worst("#ffffff") >= worst("#000000") ? "#ffffff" : "#000000";
  if (hostAccent && !hostHover) {
    // Away from the text color: dark text on a lighter hover, white text on a darker one.
    const towardLight = theme.colorNeutralForegroundOnBrand === "#000000";
    theme.colorBrandBackgroundHover = mixWith(accent, towardLight ? 255 : 0, 0.12);
    theme.colorBrandBackgroundPressed = mixWith(accent, towardLight ? 255 : 0, 0.22);
  }
}

/** Maps the host theme to a Fluent theme: the kind picks the base, the `--installo-*` variables override tokens. */
export function buildFluentTheme(host: HostTheme, forcedColors = false): Theme {
  const hc = host.kind === "highContrast" || forcedColors;
  const base: Theme = host.kind === "dark" ? webDarkTheme : hc ? teamsHighContrastTheme : webLightTheme;
  const theme: Record<string, unknown> = { ...base };
  if (!hc) {
    for (const [cssVar, tokens] of Object.entries(VAR_TO_TOKENS)) {
      const v = host.vars[cssVar];
      if (typeof v === "string" && v.length > 0) for (const tok of tokens) theme[tok] = v;
    }
    readableOnBrand(theme, host);
    const sel = host.vars["--installo-selection-fg"];
    if (sel) theme.colorNeutralForeground1Selected = sel;
    const font = host.vars["--installo-font-family"];
    if (font) theme.fontFamilyBase = font;
    const mono = host.vars["--installo-font-mono"];
    if (mono) theme.fontFamilyMonospace = mono;
  }
  return theme as unknown as Theme;
}

/** Writes defaults and host variables to the root element. CSSOM writes are not blocked by a strict CSP. */
export function applyThemeVars(root: HTMLElement, host: HostTheme): void {
  for (const [k, v] of Object.entries(THEME_DEFAULT_VARS)) root.style.setProperty(k, v);
  for (const [k, v] of Object.entries(host.vars)) if (k.startsWith("--installo-") && typeof v === "string") root.style.setProperty(k, v);
  root.dataset.themeKind = host.kind;
  root.style.colorScheme = host.kind === "dark" ? "dark" : host.kind === "light" ? "light" : "light dark";
}

/** The CSP nonce the host puts in `<meta property="csp-nonce" content="...">`. */
export function readCspNonce(doc: Document = document): string | undefined {
  const meta = doc.querySelector<HTMLMetaElement>('meta[property="csp-nonce"]');
  const v = meta?.getAttribute("content");
  return v ? v : undefined;
}

/** Griffel renderer whose runtime `<style>` tags carry the CSP nonce. */
export function createNonceRenderer(doc: Document = document): GriffelRenderer {
  const nonce = readCspNonce(doc);
  return createDOMRenderer(doc, nonce ? { styleElementAttributes: { nonce } } : undefined);
}
