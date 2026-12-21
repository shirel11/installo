import { describe, expect, it } from "vitest";
import { YamlDoc, applyEdits } from "../../src/doc/yamlDoc";
import { parseInstallDir, readyInstallDirs, resolveInstallDirPreview, safeFileName, setBaseFolder } from "../../src/state/installDir";
import { fileKind, visibleRows } from "../../src/state/installedFiles";
import { filterGroups, localCatalog, withProductValues } from "../../src/state/references";
import { buildTree } from "../../src/screens/content/tree";
import { addTranslationEdits, keyProblem, projectLanguages, suggestTextKey } from "../../src/state/translations";

describe("install folder rules (INS3004)", () => {
  it("accepts one base folder followed by [Manufacturer] and [ProductName]", () => {
    for (const v of readyInstallDirs()) expect(parseInstallDir(v).issues, v).toEqual([]);
    expect(parseInstallDir("[ProgramFiles64Folder]\\[Manufacturer]\\[ProductName]").issues).toEqual([]);
    expect(parseInstallDir("[programfilesfolder]/[manufacturer]/Tools").issues).toEqual([]);
    expect(parseInstallDir("").issues).toEqual([]);
  });
  it("explains what the build would refuse", () => {
    expect(parseInstallDir("C:\\App").issues).toEqual([{ kind: "noBase", absolute: true }]);
    expect(parseInstallDir("Contoso\\App").issues).toEqual([{ kind: "noBase", absolute: false }]);
    expect(parseInstallDir("[ProductName]\\x").issues).toEqual([{ kind: "unknownBase", name: "ProductName" }]);
    expect(parseInstallDir("[ProgramFilesFolder]\\[CommonAppDataFolder]\\App").issues).toEqual([{ kind: "extraBase", name: "CommonAppDataFolder" }]);
    expect(parseInstallDir("[ProgramFilesFolder]\\[ProductVersion]").issues).toEqual([{ kind: "badProperty", name: "ProductVersion" }]);
    expect(parseInstallDir("[ProgramFilesFolder]\\a:b").issues).toEqual([{ kind: "badSegment", segment: "a:b" }]);
  });
  it("resolves a preview with the product values", () => {
    expect(resolveInstallDirPreview("[ProgramFiles64Folder]\\[Manufacturer]\\[ProductName]", "Contoso", "3-Axis Mill Controller")).toBe("C:\\Program Files\\Contoso\\3-Axis Mill Controller");
    expect(resolveInstallDirPreview("", "Contoso", "Mill", { x86: true })).toBe("C:\\Program Files (x86)\\Contoso\\Mill");
    expect(resolveInstallDirPreview("[ProgramFiles]\\[ProductName]", "Contoso", "Mill", { perUser: true })).toBe("%LOCALAPPDATA%\\Programs\\Mill");
    expect(resolveInstallDirPreview("[LocalAppDataFolder]\\x", "Contoso", "Mill")).toBe("%LOCALAPPDATA%\\x");
    expect(resolveInstallDirPreview("C:\\App", "Contoso", "Mill")).toBe("");
    expect(safeFileName("A/B: C.")).toBe("AB C");
  });
  it("swaps the base folder and keeps the rest", () => {
    expect(setBaseFolder("[ProgramFilesFolder]\\[Manufacturer]\\[ProductName]", "LocalAppDataFolder")).toBe("[LocalAppDataFolder]\\[Manufacturer]\\[ProductName]");
    expect(setBaseFolder("", "CommonAppDataFolder")).toBe("[CommonAppDataFolder]");
    expect(setBaseFolder("MyApp", "ProgramFilesFolder")).toBe("[ProgramFilesFolder]\\MyApp");
  });
});

describe("product values in suggestions", () => {
  const raw = { product: { name: "3-Axis Mill Controller", manufacturer: "Contoso", version: "2.1.0" } };
  it("adds Manufacturer, ProductName and ProductVersion with the current value as a preview", () => {
    const cat = withProductValues({ groups: [] }, raw);
    const items = cat.groups.find((g) => g.id === "builtin")!.items;
    expect(items.find((i) => i.name === "Manufacturer")?.value).toBe("Contoso");
    expect(items.find((i) => i.name === "ProductName")?.value).toBe("3-Axis Mill Controller");
    expect(items.find((i) => i.name === "ProductVersion")?.value).toBe("2.1.0");
  });
  it("offers them in path, property, text and condition fields, and only the valid ones in an install folder", () => {
    const cat = withProductValues(localCatalog(raw), raw);
    const names = (t: Parameters<typeof filterGroups>[1]) => filterGroups(cat.groups, t, "").flatMap((g) => g.items.map((i) => i.name));
    for (const t of ["path", "property", "text", "condition"] as const) expect(names(t), t).toEqual(expect.arrayContaining(["Manufacturer", "ProductName", "ProductVersion"]));
    const dir = names("installDir");
    expect(dir).toContain("Manufacturer");
    expect(dir).toContain("ProductName");
    expect(dir).not.toContain("ProductVersion");
    expect(dir).not.toContain("ProgramFilesFolder");
  });
  it("keeps a value the server sent", () => {
    const cat = withProductValues({ groups: [{ id: "builtin", title: "x", items: [{ name: "Manufacturer", insert: "[Manufacturer]", kind: "builtin", type: "text", description: "", value: "Server" }] }] }, raw);
    expect(cat.groups[0]!.items.find((i) => i.name === "Manufacturer")!.value).toBe("Server");
  });
});

describe("new translation helpers", () => {
  it("suggests snake_case keys that are unique", () => {
    expect(suggestTextKey("Welcome to Acme!", [])).toBe("welcome_to_acme");
    expect(suggestTextKey("Welcome", ["welcome"])).toBe("welcome_2");
    expect(suggestTextKey("Welcome", ["welcome", "welcome_2"])).toBe("welcome_3");
    expect(suggestTextKey("ברוכים הבאים", [])).toBe("text");
    expect(suggestTextKey("Install ${Company} now please today", [])).toBe("install_now_please_today");
  });
  it("checks a key", () => {
    expect(keyProblem("", [])).toBe("empty");
    expect(keyProblem("a b", [])).toBe("chars");
    expect(keyProblem("a}", [])).toBe("chars");
    expect(keyProblem("Welcome", ["welcome"])).toBe("taken");
    expect(keyProblem("welcome_title", ["x"])).toBeUndefined();
  });
  it("reads the languages and writes one entry per language", () => {
    const doc = new YamlDoc("product:\n  name: A\nui:\n  languages: [en, he]\ntexts:\n  a: x\n");
    expect(projectLanguages(doc)).toEqual(["en", "he"]);
    const edits = addTranslationEdits(doc, "hello", { en: "Hello", he: "שלום" }, ["en", "he"]);
    const next = new YamlDoc(applyEdits("product:\n  name: A\nui:\n  languages: [en, he]\ntexts:\n  a: x\n", edits));
    expect(next.get(["texts", "hello"])).toEqual({ en: "Hello", he: "שלום" });
    expect(next.get(["texts", "a"])).toBe("x");
  });
  it("writes a plain string for a one language project and creates texts when missing", () => {
    const doc = new YamlDoc("product:\n  name: A\n");
    expect(projectLanguages(doc)).toEqual(["en"]);
    expect(new YamlDoc(applyEdits("product:\n  name: A\n", addTranslationEdits(doc, "hello", { en: "Hello" }, ["en"]))).get(["texts", "hello"])).toBe("Hello");
  });
});

describe("installed file rows", () => {
  const tree = buildTree(
    ["App.exe", "bin/Tool.exe", "bin/lib/Core.dll", "bin/lib/Core.pdb", "docs/Guide.pdf", "docs/img/shot.png"].map((path, i) => ({ path, size: 1000 * (i + 1) })),
  );
  it("starts collapsed: folders first, children only when open", () => {
    const closed = visibleRows(tree, new Set(), "").rows;
    expect(closed.map((r) => r.path)).toEqual(["bin", "docs", "App.exe"]);
    const open = visibleRows(tree, new Set(["bin", "bin/lib"]), "").rows;
    expect(open.map((r) => `${r.depth}:${r.path}`)).toEqual(["0:bin", "1:bin/lib", "2:bin/lib/Core.dll", "2:bin/lib/Core.pdb", "1:bin/Tool.exe", "0:docs", "0:App.exe"]);
  });
  it("searches as a flat list, best name matches first, and filters by extension", () => {
    expect(visibleRows(tree, new Set(), "core").rows.map((r) => r.path)).toEqual(["bin/lib/Core.dll", "bin/lib/Core.pdb"]);
    expect(visibleRows(tree, new Set(), "").rows.length).toBe(3);
    expect(visibleRows(tree, new Set(), "bin exe").rows.map((r) => r.path)).toEqual(["bin/Tool.exe"]);
    expect(visibleRows(tree, new Set(), "", [".exe"]).rows.map((r) => r.path)).toEqual(["bin", "App.exe"]);
    expect(visibleRows(tree, new Set(), "o", ["dll"]).rows.map((r) => r.path)).toEqual(["bin/lib/Core.dll"]);
  });
  it("caps a huge search", () => {
    const big = buildTree(Array.from({ length: 2000 }, (_, i) => ({ path: `f/file${i}.txt`, size: 1 })));
    const r = visibleRows(big, new Set(), "file");
    expect(r.rows.length).toBe(500);
    expect(r.more).toBe(1500);
  });
  it("tells the kind of a file by extension", () => {
    expect(fileKind("a.EXE")).toBe("program");
    expect(fileKind("a.dll")).toBe("library");
    expect(fileKind("a.png")).toBe("image");
    expect(fileKind("a.json")).toBe("config");
    expect(fileKind("README")).toBe("other");
  });
});
