import { describe, expect, it } from "vitest";
import { applyEdits, YamlDoc } from "../../src/doc/yamlDoc";
import { addPart, canIndent, deletePart, fallbackPart, flattenParts, indentPart, outdentPart, readParts, usageByPart } from "../../src/screens/content/optionalParts";
import { buildTree, formatSize, installEntries, mainExecutable } from "../../src/screens/content/tree";
import { suggestedEntries } from "../../src/screens/prerequisites/useSuggestions";

const run = (text: string, f: (d: YamlDoc, raw: Record<string, unknown>) => ReturnType<YamlDoc["set"]>) => {
  const d = new YamlDoc(text);
  const out = applyEdits(text, f(d, d.toJS() as Record<string, unknown>));
  return new YamlDoc(out).toJS() as Record<string, unknown>;
};

const BASE = "product:\n  name: X\nfiles:\n  - source: app/\n  - source: docs/\n    feature: Docs\n";

describe("optional parts: edits", () => {
  it("adding the first part also creates the main part", () => {
    const js = run(BASE, (d, raw) => addPart(d, readParts(raw), "Samples"));
    expect(js.features).toEqual([{ id: "Main", title: "Main program", required: true }, { id: "Samples", title: "Samples", default: false }]);
  });

  it("ids are valid and unique", () => {
    const text = BASE + "features:\n  - id: Main\n    required: true\n  - id: Samples\n";
    const js = run(text, (d, raw) => addPart(d, readParts(raw), "Samples"));
    expect((js.features as Array<{ id: string }>).map((f) => f.id)).toEqual(["Main", "Samples", "Samples2"]);
    const js2 = run(text, (d, raw) => addPart(d, readParts(raw), "1 big part!"));
    expect((js2.features as Array<{ id: string }>)[2]!.id).toMatch(/^[A-Za-z_][A-Za-z0-9_.]*$/);
  });

  const TREE = BASE + "features:\n  - id: Main\n  - id: Docs\n  - id: Samples\n";
  it("indent moves a part into the part above, outdent brings it back", () => {
    const all = readParts(new YamlDoc(TREE).toJS() as Record<string, unknown>);
    const samples = flattenParts(all).find((p) => p.id === "Samples")!;
    expect(canIndent(all, samples)).toBe(true);
    const nested = run(TREE, (d, raw) => indentPart(d, readParts(raw), flattenParts(readParts(raw)).find((p) => p.id === "Samples")!));
    expect(nested.features).toEqual([{ id: "Main" }, { id: "Docs", features: [{ id: "Samples" }] }]);
    const back = run(applyEdits(TREE, indentPart(new YamlDoc(TREE), all, samples)), (d, raw) => outdentPart(d, readParts(raw), flattenParts(readParts(raw)).find((p) => p.id === "Samples")!));
    expect(back.features).toEqual([{ id: "Main" }, { id: "Docs" }, { id: "Samples" }]);
  });

  it("the first part cannot be indented", () => {
    const all = readParts(new YamlDoc(TREE).toJS() as Record<string, unknown>);
    expect(canIndent(all, all[0]!)).toBe(false);
  });

  it("deleting a part in use moves its content to the main part", () => {
    const raw = new YamlDoc(TREE).toJS() as Record<string, unknown>;
    expect(usageByPart(raw).get("Docs")).toEqual({ files: 1, shortcuts: 0, other: 0 });
    const js = run(TREE, (d, r) => {
      const all = readParts(r);
      const docs = flattenParts(all).find((p) => p.id === "Docs")!;
      return deletePart(d, all, docs, fallbackPart(all, docs));
    });
    expect(js.features).toEqual([{ id: "Main" }, { id: "Samples" }]);
    expect(js.files).toEqual([{ source: "app/" }, { source: "docs/" }]);
  });

  it("deleting a nested part moves content to its parent", () => {
    const text = BASE + "features:\n  - id: Main\n  - id: Docs\n    features:\n      - id: Api\n  - id: Samples\n";
    const withApi = text.replace("feature: Docs", "feature: Api");
    const js = run(withApi, (d, r) => {
      const all = readParts(r);
      const api = flattenParts(all).find((p) => p.id === "Api")!;
      return deletePart(d, all, api, fallbackPart(all, api));
    });
    expect(js.files).toEqual([{ source: "app/" }, { source: "docs/", feature: "Docs" }]);
    expect((js.features as Array<Record<string, unknown>>)[1]).toEqual({ id: "Docs" });
  });
});

describe("result tree helpers", () => {
  it("maps a rule into the install folder and builds the tree with totals", () => {
    const entries = [
      ...installEntries({ index: 0, source: "publish/", target: "", exclude: [], feature: "", shorthand: false, excludeIsString: false }, [{ path: "App.exe", size: 2048 }, { path: "res/a.txt", size: 1024 }]),
      ...installEntries({ index: 1, source: "cfg/app.json", target: "config", exclude: [], feature: "", shorthand: false, excludeIsString: false }, [{ path: "app.json", size: 10 }]),
    ];
    expect(entries.map((e) => e.path)).toEqual(["App.exe", "res/a.txt", "config/app.json"]);
    const tree = buildTree(entries);
    expect(tree.count).toBe(3);
    expect(tree.folders.map((f) => [f.name, f.count])).toEqual([["config", 1], ["res", 1]]);
    expect(mainExecutable(entries, [], "App")).toBe("App.exe");
    expect(mainExecutable(entries, ["App.exe"], "Other")).toBe("App.exe");
    expect(formatSize(1536)).toBe("1.5 KB");
  });
});

describe("suggestion snippets", () => {
  it("reads the entries of a prerequisites snippet", () => {
    expect(suggestedEntries("prerequisites:\n  - dotnet-desktop-8\n")).toEqual(["dotnet-desktop-8"]);
    expect(suggestedEntries("- webview2\n")).toEqual(["webview2"]);
    expect(suggestedEntries("# nothing\n")).toEqual([]);
  });
});
