import { describe, expect, it } from "vitest";
import { excludes, isExcluded, quickPatterns } from "../../src/screens/content/exclude";

describe("exclusion globs (same rules as the build)", () => {
  it("a pattern without a slash matches any segment at any depth", () => {
    expect(excludes("*.pdb", "a/b/App.pdb")).toBe(true);
    expect(excludes("obj", "x/obj/y.dll")).toBe(true);
    expect(excludes("*.pdb", "App.dll")).toBe(false);
  });
  it("a pattern with a slash matches from the start and below a folder", () => {
    expect(excludes("docs/**", "docs/a/b.xml")).toBe(true);
    expect(excludes("docs/*.xml", "docs/a.xml")).toBe(true);
    expect(excludes("docs/*.xml", "other/docs/a.xml")).toBe(false);
    expect(excludes("locales", "locales/he/x.json")).toBe(true);
  });
  it("offers quick patterns for what is found, skipping what is already left out", () => {
    const paths = ["a.pdb", "b.pdb", "c.dll", "d.dll", "docs/a.xml", "docs/b.xml", "x.json"];
    const q = quickPatterns(paths, []).map((p) => p.glob);
    expect(q.slice(0, 2)).toEqual(["*.pdb", "*.xml"]);
    expect(q).toContain("*.dll");
    expect(q).toContain("docs/**");
    expect(q).not.toContain("*.json");
    expect(quickPatterns(paths, ["*.pdb"]).map((p) => p.glob)).not.toContain("*.pdb");
    expect(isExcluded(["*.pdb"], "a/b.pdb")).toBe(true);
  });
});
