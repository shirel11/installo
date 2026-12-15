import { readFileSync } from "node:fs";
import { join } from "node:path";
import { describe, expect, it } from "vitest";
import { enDiagnostics } from "../../src/i18n/en/diagnostics";
import { heDiagnostics } from "../../src/i18n/he/diagnostics";
import { extractDetails, hasHebrewDiagnostic, localizeDiagnostic, localizeSuggestion } from "../../src/i18n/diagnostics";
import { isolateTokens, isolateValue, makeT } from "../../src/i18n";

const LRI = "\u2066";
const PDI = "\u2069";
const HEBREW = /[\u0590-\u05FF]/;

/** Every code that has a row in docs/diagnostics.md. */
const documented = (): string[] => {
  const md = readFileSync(join(__dirname, "..", "..", "..", "..", "docs", "diagnostics.md"), "utf8");
  return [...new Set([...md.matchAll(/`(INS\d{4})`/g)].map((m) => m[1]!))].sort();
};

describe("direction isolation of code in Hebrew text", () => {
  const he = makeT("he");
  const en = makeT("en");
  it("isolates a ${...} reference given as a parameter, in Hebrew only", () => {
    const token = "${ProductName}";
    expect(he("value.unknown", { token })).toContain(LRI + token + PDI);
    expect(en("value.unknown", { token })).toBe(en("value.unknown", { token }).replace(/[\u2066-\u2069]/g, ""));
    expect(en("value.unknown", { token })).toContain(token);
  });
  it("isolates paths, versions, colors, extensions and keys given as parameters", () => {
    for (const v of ["[INSTALLDIR]", "C:\\Program Files\\Acme", "1.4.0", "#0078D4", ".sln", "ui.strings", "4.9 KB", "publish/app.exe"]) expect(isolateValue(v)).toBe(LRI + v + PDI);
  });
  it("leaves numbers, Hebrew values and already isolated values alone", () => {
    for (const v of ["3", "", "שם בעברית", "תיקייה Acme", LRI + "x" + PDI]) expect(isolateValue(v)).toBe(v);
  });
  it("wraps a run of Latin words with a code-like word as one unit, keeping the sentence period outside", () => {
    expect(isolateTokens("הריצו msiexec /i app.msi.")).toBe(`הריצו ${LRI}msiexec /i app.msi${PDI}.`);
    expect(isolateTokens("מתחיל ב-[PROPERTY] או 10.0.17763")).toBe(`מתחיל ב-${LRI}[PROPERTY]${PDI} או ${LRI}10.0.17763${PDI}`);
    expect(isolateTokens("בצורה #RRGGBB")).toBe(`בצורה ${LRI}#RRGGBB${PDI}`);
    expect(isolateTokens("חיפוש (Ctrl+K)")).toBe(`חיפוש ${LRI}(Ctrl+K)${PDI}`);
  });
  it("does not touch plain words and placeholders", () => {
    expect(isolateTokens("שירות Windows ו-MSI {name}")).toBe("שירות Windows ו-MSI {name}");
  });
  it("no Hebrew string leaves a code token with punctuation outside an isolate", async () => {
    const { he: table } = await import("../../src/i18n/he");
    const bad: string[] = [];
    for (const [k, v] of Object.entries(table)) {
      const text = isolateTokens(v).replace(/[\u2066][^\u2069]*[\u2069]/g, " ");
      for (const chunk of text.split(/\s+/)) {
        if (/[\u200E\u200F]/.test(chunk)) continue; // marked by hand
        const bare = chunk.replace(/\{[^}]*\}/g, "");
        if (!HEBREW.test(bare) && /[A-Za-z]/.test(bare) && /[\\/%@&<>=~#$_]|[A-Za-z0-9]\.[A-Za-z0-9]/.test(bare.replace(/[.,;:!?)]+$/, ""))) bad.push(`${k}: ${chunk}`);
      }
    }
    expect(bad).toEqual([]);
  });
});

describe("diagnostic catalog", () => {
  const codes = documented();
  it("reads a believable number of codes from docs/diagnostics.md", () => expect(codes.length).toBeGreaterThan(300));
  it("has a Hebrew entry for every code in docs/diagnostics.md, so a new code cannot be forgotten", () => {
    expect(codes.filter((c) => !hasHebrewDiagnostic(c))).toEqual([]);
  });
  it("has no empty entry and no entry for an unknown code", () => {
    for (const [c, v] of Object.entries(heDiagnostics)) {
      expect(codes, c).toContain(c);
      expect(HEBREW.test(v), c).toBe(true);
      expect(v.trim(), c).not.toBe("");
    }
  });
  it("has the English catalog of the same codes (generated from the docs)", () => {
    expect(Object.keys(enDiagnostics).sort()).toEqual(Object.keys(heDiagnostics).sort());
    expect(Object.keys(enDiagnostics).sort()).toEqual(codes);
  });
  it("never uses the em dash or the en dash", () => {
    for (const [c, v] of Object.entries(heDiagnostics)) expect(/[\u2013\u2014]/.test(v), c).toBe(false);
  });
});

describe("localizeDiagnostic", () => {
  const msg = "Unknown key 'shortcut' at installo.yaml(12,1). Did you mean 'shortcuts'?";
  it("returns nothing in English, so the English UI is unchanged", () => {
    expect(localizeDiagnostic("en", { code: "INS1002", message: msg })).toBeUndefined();
  });
  it("gives the Hebrew sentence and the quoted values of the message", () => {
    const d = localizeDiagnostic("he", { code: "INS1002", message: msg })!;
    expect(d.text).toBe(isolateTokens(heDiagnostics.INS1002!));
    expect(d.details).toEqual(["shortcut", "shortcuts"]);
  });
  it("shows an unknown code and a missing code as they are", () => {
    expect(localizeDiagnostic("he", { code: "INS9999", message: "x" })).toBeUndefined();
    expect(localizeDiagnostic("he", { message: "x" })).toBeUndefined();
  });
  it("explains ICE rules generally and keeps the message for the details", () => {
    expect(localizeDiagnostic("he", { code: "ICE03", message: "x" })?.text).toMatch(HEBREW);
  });
  it("localizes YAML syntax errors by the parser code, with the position", () => {
    const d = localizeDiagnostic("he", { yamlCode: "DUPLICATE_KEY", message: "Map keys must be unique at line 2, column 1:" })!;
    expect(d.text).toContain("המפתח מופיע פעמיים");
    expect(d.text).toContain("שורה 2, עמודה 1");
    expect(localizeDiagnostic("he", { yamlCode: "SOMETHING_NEW", message: "?" })?.text).toContain("שגיאת תחביר");
  });
  it("extracts quoted values without apostrophes of ordinary words", () => {
    expect(extractDetails("The file doesn't exist: 'a.txt' and `b` and \"c d\" and 'a.txt'")).toEqual(["a.txt", "b", "c d"]);
  });
});

describe("localizeSuggestion", () => {
  it("is nothing in English or for an unknown kind", () => {
    expect(localizeSuggestion("en", { kind: "service", title: "Install A.exe as a Windows service", reason: "r" })).toBeUndefined();
    expect(localizeSuggestion("he", { kind: "mystery", title: "T", reason: "r" })).toBeUndefined();
  });
  it("takes the value out of the title and keeps the English reason", () => {
    const s = localizeSuggestion("he", { kind: "service", title: "Install AcmeAgent.Service.exe as a Windows service", reason: "It looks like a service." })!;
    expect(s.title).toContain("AcmeAgent.Service.exe");
    expect(s.title).toMatch(HEBREW);
    expect(s.reason).toMatch(HEBREW);
    expect(s.original).toBe("It looks like a service.");
  });
  it("covers the kinds of the server", () => {
    const kinds = ["prerequisite", "service", "firewall", "urlReservation", "license", "mainExecutable", "icon", "configFile", "signing", "files"];
    for (const kind of kinds) expect(localizeSuggestion("he", { kind, title: "Title", reason: "r" })?.reason, kind).toMatch(HEBREW);
  });
});
