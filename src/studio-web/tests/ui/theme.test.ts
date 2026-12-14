import { describe, expect, it } from "vitest";
import { INSTALLO_VARS, applyThemeVars, buildFluentTheme, createNonceRenderer, readCspNonce } from "../../src/theme/theme";
import { devTheme } from "../../src/host/devHost";

describe("theme", () => {
  it("lists exactly the 24 variables the host sends", () => {
    expect(INSTALLO_VARS).toHaveLength(24);
    expect(new Set(INSTALLO_VARS).size).toBe(24);
  });
  it("maps host variables onto Fluent tokens and keeps defaults for missing ones", () => {
    const light = buildFluentTheme({ kind: "light", vars: {} });
    const t = buildFluentTheme({ kind: "light", vars: { "--installo-bg": "#123456", "--installo-accent": "#ff0000", "--installo-fg": "#abcdef" } });
    expect(t.colorNeutralBackground1).toBe("#123456");
    expect(t.colorBrandBackground).toBe("#ff0000");
    expect(t.colorNeutralForeground1).toBe("#abcdef");
    expect(t.colorNeutralBackground2).toBe(light.colorNeutralBackground2);
  });
  it("dark and high contrast pick their own base; forced colors wins over host colors", () => {
    expect(buildFluentTheme(devTheme("dark")).colorNeutralBackground1).toBe("#1f1f1f");
    const hc = buildFluentTheme({ kind: "highContrast", vars: { "--installo-bg": "#123456" } });
    expect(hc.colorNeutralBackground1).not.toBe("#123456");
    const forced = buildFluentTheme({ kind: "light", vars: { "--installo-bg": "#123456" } }, true);
    expect(forced.colorNeutralBackground1).not.toBe("#123456");
  });
  it("writes variables with CSSOM, not inline style attributes", () => {
    const el = document.createElement("div");
    applyThemeVars(el, { kind: "dark", vars: { "--installo-bg": "#000", other: "x" } });
    expect(el.style.getPropertyValue("--installo-bg")).toBe("#000");
    expect(el.style.getPropertyValue("--installo-font-mono")).toContain("Cascadia");
    expect(el.dataset.themeKind).toBe("dark");
  });
  it("reads the CSP nonce from the meta tag and gives it to the style renderer", () => {
    const meta = document.createElement("meta");
    meta.setAttribute("property", "csp-nonce");
    meta.setAttribute("content", "abc123");
    document.head.appendChild(meta);
    expect(readCspNonce()).toBe("abc123");
    const r = createNonceRenderer();
    expect(r.styleElementAttributes).toMatchObject({ nonce: "abc123" });
    meta.remove();
    expect(readCspNonce()).toBeUndefined();
  });
});
