import * as assert from "node:assert/strict";
import { describe, it } from "node:test";
import { buildTheme, mapKind, themeCss, themeVarMap } from "../../src/theme";

describe("theme mapping", () => {
  it("maps VS Code theme kinds to protocol kinds", () => {
    assert.equal(mapKind(1), "light");
    assert.equal(mapKind(2), "dark");
    assert.equal(mapKind(3), "highContrast");
    assert.equal(mapKind(4), "highContrast");
  });

  it("points --installo variables at VS Code variables", () => {
    const t = buildTheme(2);
    assert.equal(t.kind, "dark");
    assert.equal(t.vars["--installo-bg"], "var(--vscode-editor-background)");
    assert.equal(t.vars["--installo-fg"], "var(--vscode-editor-foreground)");
    assert.equal(Object.keys(t.vars).length, Object.keys(themeVarMap).length);
    for (const k of Object.keys(t.vars)) {
      assert.match(k, /^--installo-/);
    }
  });

  it("renders :root css", () => {
    const css = themeCss(buildTheme(1));
    assert.match(css, /^:root \{/);
    assert.match(css, /--installo-accent: var\(--vscode-button-background\);/);
  });
});
