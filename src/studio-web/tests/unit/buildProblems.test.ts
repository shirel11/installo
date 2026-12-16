import { describe, expect, it } from "vitest";
import { shapeMessage, projectFolder, relativeTo } from "../../src/components/diagnosticMessage";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { buildProblemsStale, computeProblems, mergeBuildProblems, tally } from "../../src/state/problems";
import { makeT } from "../../src/i18n";

const t = makeT("en");
const TEXT = "product:\n  name: A\n  manufacturer: B\n  version: 1.0.0\n  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93\nfiles: [a/]\n";
const doc = new YamlDoc(TEXT);

describe("merging build diagnostics into the problems", () => {
  const editor = computeProblems(doc, TEXT, [{ code: "INS3032", severity: 2, message: "Everyone has full control.", range: { start: { line: 5, character: 0 } } }], t);

  it("adds build-only diagnostics, marked as build", () => {
    const merged = mergeBuildProblems(editor, [{ code: "INS3029", severity: "error", message: "The logo is missing." }, { code: "INS5101", severity: "warning", message: "13 files are not signed." }], doc, TEXT, "installo.yaml");
    expect(merged).toHaveLength(editor.length + 2);
    expect(merged.filter((p) => p.source === "build").map((p) => p.code)).toEqual(["INS3029", "INS5101"]);
    expect(tally(merged).errors).toBe(1);
  });

  it("drops a build diagnostic that says the same as an editor problem", () => {
    const merged = mergeBuildProblems(editor, [{ code: "INS3032", severity: "warning", message: "Everyone  has full control.", range: { start: { line: 5, character: 0 } } }], doc, TEXT, "installo.yaml");
    expect(merged).toHaveLength(editor.length);
  });

  it("drops a build diagnostic without a place that repeats a located editor problem", () => {
    const merged = mergeBuildProblems(editor, [{ code: "INS3032", severity: "warning", message: "Everyone has full control." }], doc, TEXT, "installo.yaml");
    expect(merged).toHaveLength(editor.length);
  });

  it("keeps two diagnostics of the same code at different places", () => {
    const merged = mergeBuildProblems([], [{ code: "INS3032", message: "x", range: { start: { line: 1, character: 0 } } }, { code: "INS3032", message: "x", range: { start: { line: 2, character: 0 } } }], doc, TEXT, "installo.yaml");
    expect(merged).toHaveLength(2);
  });

  it("finds the field of a build diagnostic from its 1-based line, only for the YAML file", () => {
    const own = mergeBuildProblems([], [{ code: "INS1001", severity: "error", message: "m", line: 6, column: 1 }], doc, TEXT, "installo.yaml")[0]!;
    expect(own.path?.[0]).toBe("files");
    const other = mergeBuildProblems([], [{ code: "INS1001", severity: "error", message: "m", file: "C:\\x\\other.yaml", line: 6 }], doc, TEXT, "installo.yaml")[0]!;
    expect(other.offset).toBeUndefined();
  });

  it("sends a signing diagnostic to the Signing page", () => {
    const p = mergeBuildProblems([], [{ code: "INS5101", severity: "warning", message: "not signed" }], doc, TEXT, "installo.yaml")[0]!;
    expect(p.page).toBe("signing");
  });

  it("knows when the build's problems are stale", () => {
    const s = { lastBuild: { diagnostics: [{}], text: "a" }, text: "b", build: { status: "failed" } };
    expect(buildProblemsStale(s)).toBe(true);
    expect(buildProblemsStale({ ...s, text: "a" })).toBe(false);
    expect(buildProblemsStale({ ...s, build: { status: "running" } })).toBe(false);
    expect(buildProblemsStale({ ...s, lastBuild: { diagnostics: [], text: "a" } })).toBe(false);
  });
});

describe("shapeMessage", () => {
  const folder = "C:/Users/me/proj";
  const many = "13 files are not Authenticode signed: 'C:\\Users\\me\\proj\\bin\\Release\\a.dll', 'C:\\Users\\me\\proj\\bin\\Release\\b.dll', 'C:\\Users\\me\\proj\\bin\\Release\\c.dll' and 10 more. Sign them before packaging.";

  it("takes a list of files out of the sentence, relative to the project", () => {
    const s = shapeMessage(many, folder);
    expect(s.text).toBe("13 files are not Authenticode signed. Sign them before packaging.");
    expect(s.files).toEqual(["bin\\Release\\a.dll", "bin\\Release\\b.dll", "bin\\Release\\c.dll"]);
    expect(s.more).toBe(10);
  });

  it("makes a single path relative inside the sentence", () => {
    const s = shapeMessage("ui.logo 'a.ico' must exist (looked for 'C:\\Users\\me\\proj\\src\\a.ico').", folder);
    expect(s.files).toEqual([]);
    expect(s.text).toContain("looked for 'src\\a.ico'");
  });

  it("does not take two separate paths of one sentence for a list", () => {
    const s = shapeMessage("'src\\a.ico' must exist (looked for 'C:\\Users\\me\\proj\\src\\a.ico'). Paths are relative.", folder);
    expect(s.files).toEqual([]);
    expect(s.text).toBe("'src\\a.ico' must exist (looked for 'src\\a.ico'). Paths are relative.");
  });

  it("leaves paths outside the project and plain messages alone", () => {
    expect(shapeMessage("see 'D:\\other\\x.dll'", folder).text).toBe("see 'D:\\other\\x.dll'");
    expect(shapeMessage("Unknown key.", folder)).toEqual({ text: "Unknown key.", files: [], more: 0 });
  });

  it("finds the project folder of a file URI", () => {
    expect(projectFolder("file:///C:/Users/me/proj/installo.yaml")).toBe("C:/Users/me/proj");
    expect(projectFolder("untitled:1")).toBeUndefined();
    expect(relativeTo("c:\\USERS\\me\\proj\\a.txt", folder)).toBe("a.txt");
  });
});
