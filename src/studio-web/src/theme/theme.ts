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
