/** Theme payload of the host protocol. */
export interface ThemeMessage {
  kind: "light" | "dark" | "highContrast";
  vars: Record<string, string>;
}

/** VS Code `ColorThemeKind` values (the numbers are part of the stable API). */
const enum Kind {
  Light = 1,
  Dark = 2,
  HighContrast = 3,
  HighContrastLight = 4,
}

/** Maps an `--installo-*` variable to the VS Code CSS variable that feeds it. */
export const themeVarMap: Readonly<Record<string, string>> = {
  "--installo-bg": "--vscode-editor-background",
  "--installo-fg": "--vscode-editor-foreground",
  "--installo-bg-subtle": "--vscode-sideBar-background",
  "--installo-bg-raised": "--vscode-editorWidget-background",
  "--installo-border": "--vscode-panel-border",
  "--installo-accent": "--vscode-button-background",
  "--installo-accent-hover": "--vscode-button-hoverBackground",
  "--installo-accent-fg": "--vscode-button-foreground",
  "--installo-focus": "--vscode-focusBorder",
  "--installo-link": "--vscode-textLink-foreground",
  "--installo-muted": "--vscode-descriptionForeground",
  "--installo-hover": "--vscode-list-hoverBackground",
  "--installo-selection": "--vscode-list-activeSelectionBackground",
  "--installo-selection-fg": "--vscode-list-activeSelectionForeground",
  "--installo-input-bg": "--vscode-input-background",
  "--installo-input-fg": "--vscode-input-foreground",
  "--installo-input-border": "--vscode-input-border",
  "--installo-danger": "--vscode-errorForeground",
  "--installo-warning": "--vscode-editorWarning-foreground",
  "--installo-info": "--vscode-editorInfo-foreground",
  "--installo-success": "--vscode-testing-iconPassed",
  "--installo-font-family": "--vscode-font-family",
  "--installo-font-size": "--vscode-font-size",
  "--installo-font-mono": "--vscode-editor-font-family",
};

/** Maps the numeric `ColorThemeKind` to the protocol kind. */
export function mapKind(kind: number): ThemeMessage["kind"] {
  switch (kind) {
    case Kind.Light:
      return "light";
    case Kind.HighContrast:
    case Kind.HighContrastLight:
      return "highContrast";
    default:
      return "dark";
  }
}

/**
 * Builds the theme message. The values are `var(--vscode-...)` references, so the browser resolves them
 * live from the VS Code theme (a webview defines all `--vscode-*` variables on its root element).
 */
export function buildTheme(kind: number): ThemeMessage {
  const vars: Record<string, string> = {};
  for (const [name, source] of Object.entries(themeVarMap)) {
    vars[name] = `var(${source})`;
  }
  return { kind: mapKind(kind), vars };
}

/** CSS text that declares the variables on `:root`, for hosts that also want a static fallback. */
export function themeCss(theme: ThemeMessage): string {
  const lines = Object.entries(theme.vars).map(([k, v]) => `  ${k}: ${v};`);
  return `:root {\n${lines.join("\n")}\n}`;
}
