import { describe, expect, it } from "vitest";
import { YamlDoc, applyEdits } from "../../src/doc/yamlDoc";
import { validateProject } from "../../src/schema/validate";
import { pageOfCode } from "../../src/doc/nav";
import { computeProblems, danglingReferences, problemSummary, tally } from "../../src/state/problems";
import { countRefs, removeWithRefs } from "../../src/state/refEdits";
import { isValidPortList } from "../../src/screens/system/portRules";
import { numberedKey, readTexts } from "../../src/screens/texts/textsModel";
import { fakeResolveFiles } from "../../src/host/devHost";
import { isolateTokens, makeT } from "../../src/i18n";
import { buildFluentTheme, contrastRatio } from "../../src/theme/theme";
import { devTheme } from "../../src/host/devHost";
import { languageLabel, LANGUAGES } from "../../src/screens/look/languages";

const t = makeT("en");
const BASE = "product:\n  name: A\n  manufacturer: B\n  version: 1.0.0\n  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93\nfiles: [a/]\n";

describe("schema: one of several shapes reports only the closest one (S1)", () => {
  it("an incomplete footer button reports the empty action, not the other shapes", () => {
    const text = BASE + "ui:\n  screens:\n    welcome:\n      buttons:\n        - id: help\n          text: Help\n          side: left\n          action:\n            run: \"\"\n";
    const issues = validateProject(new YamlDoc(text).toJS());
    const messages = issues.map((i) => `${i.path.join(".")}:${i.key}`);
    expect(messages.some((m) => m.endsWith("is required") || m.includes("unknownKey"))).toBe(false);
    for (const i of issues) expect(i.path.join(".")).toContain("buttons.0");
  });
});

describe("problems (S3, S5, S8)", () => {
  it("maps host codes without a location to the page of their area", () => {
    expect(pageOfCode("INS5101")).toBe("signing");
    expect(pageOfCode("INS4010")).toBe("upgrades");
    expect(pageOfCode("INS3001")).toBe("results");
    expect(pageOfCode("nope")).toBeUndefined();
  });
  it("sends INS5101 to the Signing page and keeps the page on the problem", () => {
    const doc = new YamlDoc(BASE);
    const p = computeProblems(doc, doc.text, [{ range: { start: { line: 1, character: 2 }, end: { line: 1, character: 6 } }, severity: 2, code: "INS5101", message: "Not signed." }], t).find((x) => x.code === "INS5101")!;
    expect(p.page).toBe("signing");
  });
  it("counts errors and warnings once and says what is counted", () => {
    const c = tally([{ severity: "error" }, { severity: "warning" }, { severity: "info" }]);
    expect(c.toFix).toBe(2);
    expect(problemSummary(t, c, false)).toBe("1 error, 1 warning");
    expect(problemSummary(t, c, true)).toBe("1 error, 1 warning, 1 note");
  });
  it("reports a reference to nothing as a problem on its field", () => {
    const doc = new YamlDoc(BASE.replace("name: A", "name: ${text:gone}"));
    const dangling = danglingReferences(doc, t);
    expect(dangling).toHaveLength(1);
    expect(dangling[0]!.path).toEqual(["product", "name"]);
  });
  it("counts uses of a key and can clear them when the key is removed", () => {
    const text = BASE.replace("name: A", "name: ${Brand} x") + "variables:\n  Brand: Acme\n";
    const doc = new YamlDoc(text);
    expect(countRefs(text, "variables", "Brand")).toBe(1);
    const out = applyEdits(text, removeWithRefs(doc, "variables", "Brand", true));
    expect(out).not.toContain("${Brand}");
    expect(out).not.toContain("variables");
    const kept = applyEdits(text, removeWithRefs(doc, "variables", "Brand", false));
    expect(kept).toContain("${Brand}");
  });
});

describe("firewall ports (S2)", () => {
  it.each(["80", "1", "65535", "80,443", "5000-5010", "[HTTPS_PORT]", ""])("accepts %s", (v) => expect(isValidPortList(v)).toBe(true));
  it.each(["99999", "abc", "0", "80,", "10-5", "70000-70001", "-3"])("rejects %s", (v) => expect(isValidPortList(v)).toBe(false));
});

describe("translations (S6, S21)", () => {
  it("a key is missing when a language has no value, a plain text is complete, a new empty key is missing everywhere", () => {
    const rows = readTexts({ a: { en: "x" }, b: "same", c: "" , d: { en: "x", he: "y" } }, ["en", "he"]);
    const by = Object.fromEntries(rows.map((r) => [r.key, r.missing]));
    expect(by.a).toEqual(["he"]);
    expect(by.b).toEqual([]);
    expect(by.c).toEqual(["en", "he"]);
    expect(by.d).toEqual([]);
  });
  it("names new keys text1, text2", () => {
    expect(numberedKey("text", [])).toBe("text1");
    expect(numberedKey("text", ["text1", "text2"])).toBe("text3");
  });
});

describe("demo host data is coherent (S4, S9)", () => {
  it("a rule that matches one file lists one file, and exclude globs apply", () => {
    expect(fakeResolveFiles("config/app.json").total).toBe(1);
    const all = fakeResolveFiles("publish/");
    expect(all.total).toBeGreaterThan(5);
    expect(fakeResolveFiles("publish/", ["*.pdb"]).total).toBeLessThan(all.total);
  });
});

describe("Hebrew text helpers (S17, S19, S20)", () => {
  it("handles plurals", () => {
    expect(t("files.detected", { count: 1 })).not.toMatch(/files/);
    expect(t("files.detected", { count: 2 })).toMatch(/2/);
    const he = makeT("he");
    expect(he("files.detected", { count: 1 })).not.toContain("קבצים");
  });
  it("isolates Latin tokens left to right", () => {
    expect(isolateTokens("שימוש ב-${text:key} וצבע #FF00AA וקובץ .sln")).toBe("שימוש ב-\u2066${text:key}\u2069 וצבע \u2066#FF00AA\u2069 וקובץ \u2066.sln\u2069");
    expect(makeT("he")("tree.folderMeta", { count: 2, size: "4.9 KB" })).toContain("\u20664.9 KB\u2069");
    expect(makeT("en")("tree.folderMeta", { count: 2, size: "4.9 KB" })).not.toContain("\u2066");
  });
  it("names a language native name first in Hebrew", () => {
    const he = LANGUAGES.find((l) => l.culture === "he")!;
    expect(languageLabel(he, "en")).toBe("Hebrew (\u05E2\u05D1\u05E8\u05D9\u05EA)");
    expect(languageLabel(he, "he").replace(/[\u2066\u2068\u2069]/g, "")).toBe("\u05E2\u05D1\u05E8\u05D9\u05EA (Hebrew)");
  });
});

describe("theme (S18)", () => {
  it.each(["dark", "light"] as const)("text on the main button has enough contrast in the %s theme", (kind) => {
    const theme = buildFluentTheme(devTheme(kind));
    expect(contrastRatio(theme.colorNeutralForegroundOnBrand, theme.colorBrandBackground)!).toBeGreaterThanOrEqual(4.5);
  });
});
