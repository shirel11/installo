import { describe, expect, it } from "vitest";
import { applyEdits, YamlDoc } from "../../src/doc/yamlDoc";
import { enSteps } from "../../src/i18n/en/steps";
import { heSteps } from "../../src/i18n/he/steps";
import { makeT } from "../../src/i18n";
import { addItem, copyRecipe, detachCheck, duplicateListItem, moveListItem, moveToLane, newCheck, newStep, removeListItem, setModes, setStage, withCheckKind, withStepKind, type SeedContext } from "../../src/screens/steps/edits";
import {
  checkHints,
  isRelativeEntry,
  relativeEntry,
  checkModeNote,
  formatMb,
  idCounts,
  isDangerousTarget,
  laneOf,
  readChecks,
  readPageFields,
  readSteps,
  stepHints,
  stepModeNote,
  suggestPropertyName,
  uniqueStepId,
} from "../../src/screens/steps/model";
import { checkSummary, placeLabel, stepSummary } from "../../src/screens/steps/summary";

const HEAD = `product:
  name: 3-Axis Mill Controller
  manufacturer: Contoso
  version: 1.0.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
files: [publish/]
`;
const PAGES = `${HEAD}pages:
  - id: toolkit
    title: Toolkit
    blocks:
      - text: Pick the folder
      - field: { id: TOOLKIT_PATH, label: Toolkit folder, type: path }
      - field: { id: PORT, label: Port, type: port }
`;
const seed: SeedContext = { message: (kind) => `msg ${kind}`, folderRef: "[TOOLKIT_PATH]", script: "${asset:Probe}" };
const apply = (text: string, build: (d: YamlDoc) => ReturnType<YamlDoc["set"]>) => applyEdits(text, build(new YamlDoc(text)));
const js = (text: string) => new YamlDoc(text).toJS() as Record<string, any>;
const en = makeT("en");
const he = makeT("he");

describe("steps model", () => {
  it("reads defaults, a text or a list in `on`, and puts uninstall only steps in their own lane", () => {
    const raw = js(`${HEAD}steps:
  - { id: a, copy: "[X]", to: "[INSTALLDIR]" }
  - { id: b, at: beforeFiles, on: [install, upgrade], run: tool.exe }
  - { id: c, on: uninstall, closeApp: Sample.exe }
  - { id: d, at: end, on: [install, uninstall], delete: logs }
`);
    const steps = readSteps(raw);
    expect(steps.map((s) => s.kind)).toEqual(["copy", "run", "closeApp", "delete"]);
    expect(steps.map((s) => s.at)).toEqual(["afterFiles", "beforeFiles", "afterFiles", "end"]);
    expect(steps.map((s) => s.on)).toEqual([["install"], ["install", "upgrade"], ["uninstall"], ["install", "uninstall"]]);
    expect(steps.map(laneOf)).toEqual(["afterFiles", "beforeFiles", "uninstall", "end"]);
  });

  it("reads checks of both places and finds every field with its address", () => {
    const raw = js(`${PAGES.replace("type: path }", "type: path, checks: [ { folderExists: true, message: no } ] }")}checks:
  - { value: "[INSTALLDIR]", freeSpaceMb: 2000, severity: warning, message: low }
`);
    expect(readChecks(raw.checks)[0]).toMatchObject({ kind: "freeSpaceMb", severity: "warning", value: "[INSTALLDIR]", kindValue: 2000 });
    const fields = readPageFields(raw);
    expect(fields.map((f) => [f.id, f.type, f.pageId, f.path.join(".")])).toEqual([
      ["TOOLKIT_PATH", "path", "toolkit", "pages.0.blocks.1.field"],
      ["PORT", "port", "toolkit", "pages.0.blocks.2.field"],
    ]);
    expect(readChecks((raw.pages[0].blocks[1].field as any).checks)[0]!.kind).toBe("folderExists");
  });

  it("makes ids from the kind and keeps them unique", () => {
    expect(uniqueStepId("copy", [])).toBe("copy");
    expect(uniqueStepId("createFolder", ["create-folder"])).toBe("create-folder-2");
    expect(uniqueStepId("copy", ["copy", "copy-2"])).toBe("copy-3");
  });

  it("explains per mode what happens to what a step made earlier", () => {
    const [install, upgradeToo, removal, keeper] = readSteps(js(`${HEAD}steps:
  - { id: a, copy: x, to: y }
  - { id: b, on: [install, upgrade], copy: x, to: y }
  - { id: c, on: uninstall, run: stop.cmd }
  - { id: d, copy: x, to: y, onUninstall: keep }
`));
    expect(stepModeNote(install!, "install")).toEqual({ note: undefined, dim: false });
    expect(stepModeNote(install!, "upgrade")).toEqual({ note: "notNowStays", dim: true });
    expect(stepModeNote(upgradeToo!, "upgrade")).toEqual({ note: "refreshes", dim: false });
    expect(stepModeNote(install!, "uninstall")).toEqual({ note: "removedBack", dim: true });
    expect(stepModeNote(keeper!, "uninstall")).toEqual({ note: "staysAfterRemoval", dim: true });
    expect(stepModeNote(removal!, "uninstall")).toEqual({ note: "runsOnRemoval", dim: false });
    expect(stepModeNote(removal!, "install")).toEqual({ note: "installOnly", dim: true });
  });

  it("dims the checks of a page that an upgrade does not show", () => {
    const raw = js(`${HEAD}pages:\n  - { id: first, title: First, flow: install, blocks: [ { text: a } ] }\n  - { id: other, title: Other, blocks: [ { text: a } ] }\n`);
    expect(checkModeNote("upgrade", "first", raw)).toEqual({ note: "upgradeSkipped", dim: true });
    expect(checkModeNote("upgrade", "other", raw).dim).toBe(false);
    expect(checkModeNote("upgrade", "ready", raw).dim).toBe(false);
    expect(checkModeNote("uninstall", "other", raw).dim).toBe(true);
  });

  it("finds the obvious mistakes without building", () => {
    const raw = js(`${PAGES}steps:
  - { id: dup, copy: "", to: "" }
  - { id: dup, delete: "C:\\\\" }
  - { copy: x, to: y, at: end }
  - { id: run1, at: beforeFiles, run: bin\\tool.exe }
checks:
  - { value: "[PORT]", contains: [], message: "" }
`);
    const steps = readSteps(raw);
    const checks = readChecks(raw.checks);
    const fields = readPageFields(raw);
    const ids = idCounts(steps, [checks]);
    expect(stepHints(steps[0]!, { ids }).map((h) => h.key)).toEqual(["steps.hint.valueMissing.copy", "steps.hint.toMissing", "steps.hint.duplicateId"]);
    expect(stepHints(steps[1]!, { ids }).map((h) => h.key)).toContain("steps.hint.dangerous");
    expect(stepHints(steps[2]!, { ids }).map((h) => h.key)).toEqual(["steps.hint.idMissing"]);
    expect(stepHints(steps[3]!, { ids }).map((h) => h.key)).toEqual(["steps.hint.notInstalledYet"]);
    const ctx = { fields, ids, screens: ["ready", "toolkit"], scripts: [] };
    expect(checkHints(checks[0]!, "top", ctx).map((h) => h.key)).toEqual(["steps.hint.messageMissing", "steps.hint.notAPath", "steps.hint.listEmpty"]);
    // A folder check on a field that is not a path.
    expect(checkHints(readChecks([{ folderExists: true, message: "m" }])[0]!, "field", { ...ctx, fieldType: "text" }).map((h) => h.key)).toEqual(["steps.hint.notAPath"]);
    expect(checkHints(readChecks([{ folderExists: true, message: "m" }])[0]!, "field", { ...ctx, fieldType: "path" })).toEqual([]);
    expect(checkHints(readChecks([{ matches: "(", message: "m" }])[0]!, "field", ctx).map((h) => h.key)).toEqual(["steps.hint.badPattern"]);
  });

  it("refuses system folders and drives as a delete target", () => {
    expect(isDangerousTarget("C:\\")).toBe(true);
    expect(isDangerousTarget("[WindowsFolder]")).toBe(true);
    expect(isDangerousTarget("[INSTALLDIR]\\logs")).toBe(false);
  });

  it("suggests a property name from the question and a size as GB when whole", () => {
    expect(suggestPropertyName("Toolkit folder", [])).toBe("TOOLKIT_FOLDER");
    expect(suggestPropertyName("Toolkit folder", ["TOOLKIT_FOLDER"])).toBe("TOOLKIT_FOLDER_2");
    expect(suggestPropertyName("   ", [])).toBe("FOLDER_PATH");
    expect(suggestPropertyName("2nd folder", [])).toBe("P_2ND_FOLDER");
    expect(formatMb(2048)).toEqual({ value: 2, unit: "GB" });
    expect(formatMb(2000)).toEqual({ value: 2000, unit: "MB" });
  });
});

describe("steps edits", () => {
  it("adds, duplicates, moves and removes steps, and the list key goes with the last one", () => {
    let text = HEAD;
    text = apply(text, addItem(["steps"], newStep("copy", "beforeFiles", [], seed)));
    expect(js(text).steps).toEqual([{ id: "copy", at: "beforeFiles", copy: "[TOOLKIT_PATH]", to: "[INSTALLDIR]" }]);
    text = apply(text, addItem(["steps"], newStep("closeApp", "uninstall", ["copy"], seed)));
    expect(js(text).steps[1]).toEqual({ id: "close-app", on: "uninstall", closeApp: "" });
    text = apply(text, duplicateListItem(["steps"], 0, (c) => (c.id = "copy-2")));
    expect(js(text).steps.map((s: any) => s.id)).toEqual(["copy", "copy-2", "close-app"]);
    text = apply(text, moveListItem(["steps"], 0, 2));
    expect(js(text).steps.map((s: any) => s.id)).toEqual(["copy-2", "close-app", "copy"]);
    text = apply(text, removeListItem(["steps"], 0));
    text = apply(text, removeListItem(["steps"], 0));
    text = apply(text, removeListItem(["steps"], 0));
    expect(js(text).steps).toBeUndefined();
  });

  it("writes defaults by taking the key out: stage afterFiles, mode install", () => {
    const base = `${HEAD}steps:\n  - { id: a, at: end, on: [install, upgrade], run: x.ps1 }\n`;
    expect(js(apply(base, setStage(0, "afterFiles"))).steps[0].at).toBeUndefined();
    expect(js(apply(base, setStage(0, "beforeFiles"))).steps[0].at).toBe("beforeFiles");
    expect(js(apply(base, setModes(0, ["install"]))).steps[0].on).toBeUndefined();
    expect(js(apply(base, setModes(0, ["install", "repair"]))).steps[0].on).toEqual(["install", "repair"]);
    expect(js(apply(base, setModes(0, ["uninstall"]))).steps[0].on).toBe("uninstall");
  });

  it("moves a step between lanes by changing when it happens", () => {
    const base = `${HEAD}steps:\n  - { id: a, run: x.ps1 }\n`;
    expect(js(apply(base, moveToLane(0, "end"))).steps[0]).toMatchObject({ at: "end", run: "x.ps1" });
    const removal = apply(base, moveToLane(0, "uninstall"));
    expect(js(removal).steps[0].on).toBe("uninstall");
    // Back to an install lane: the uninstall only mode goes, the stage is set.
    expect(js(apply(removal, moveToLane(0, "beforeFiles"))).steps[0]).toEqual({ id: "a", at: "beforeFiles", run: "x.ps1" });
  });

  it("changes the kind and keeps the common keys", () => {
    const step = withStepKind({ id: "a", at: "end", when: "X", status: "s", copy: "q", to: "z", include: ["*.dll"] }, "createFolder", seed);
    expect(step).toEqual({ id: "a", at: "end", when: "X", status: "s", createFolder: "[INSTALLDIR]\\data" });
    const check = withCheckKind({ value: "[INSTALLDIR]", folderExists: true, message: "m", severity: "warning" }, "freeSpaceMb", "top", seed);
    expect(Object.keys(check)).toEqual(["value", "freeSpaceMb", "message", "severity"]);
    expect(check.freeSpaceMb).toBe(1000);
  });

  it("builds a new check for a field (nothing to check) and for the whole project (a value)", () => {
    expect(newCheck("contains", "field", seed)).toEqual({ contains: [], message: "msg contains" });
    expect(newCheck("freeSpaceMb", "top", seed)).toEqual({ value: "[INSTALLDIR]", freeSpaceMb: 1000, message: "msg freeSpaceMb" });
    expect(newCheck("portFree", "top", seed)).toEqual({ value: "[TOOLKIT_PATH]", portFree: true, message: "msg portFree" });
    expect(newCheck("script", "top", seed).script).toBe("${asset:Probe}");
  });
});

describe("the recipe: copy a folder the user chose", () => {
  const base = {
    label: "Toolkit folder",
    property: "TOOLKIT_PATH",
    pageTitle: "Toolkit",
    contains: ["bin\\Toolkit.exe", "config\\*.json"],
    to: "[INSTALLDIR]",
    messages: { missing: "Missing.", notRight: "Not the toolkit.", status: "Copying..." },
  };

  it("makes a page for a new install, the field with its checks and the copy step, as one edit", () => {
    const raw = js(HEAD);
    const { builder, result } = copyRecipe({ ...base, pageId: undefined }, raw);
    const doc = new YamlDoc(HEAD);
    const edits = builder(doc);
    const out = js(applyEdits(HEAD, edits));
    expect(result).toEqual({ property: "TOOLKIT_PATH", stepId: "copy-folder" });
    expect(out.pages).toEqual([
      {
        id: "page1",
        title: "Toolkit",
        flow: "install",
        blocks: [
          {
            field: {
              id: "TOOLKIT_PATH",
              type: "path",
              label: "Toolkit folder",
              required: true,
              checks: [
                { folderExists: true, message: "Missing." },
                { contains: ["bin\\Toolkit.exe", "config\\*.json"], message: "Not the toolkit." },
              ],
            },
          },
        ],
      },
    ]);
    expect(out.steps).toEqual([{ id: "copy-folder", at: "beforeFiles", when: "TOOLKIT_PATH", status: "Copying...", copy: "[TOOLKIT_PATH]", to: "[INSTALLDIR]" }]);
  });

  it("puts the question on an existing page, or uses an existing field and keeps its other checks", () => {
    const onPage = js(applyEdits(PAGES, copyRecipe({ ...base, property: "SECOND", pageId: "toolkit", contains: [] }, js(PAGES)).builder(new YamlDoc(PAGES))));
    expect(onPage.pages[0].blocks.at(-1).field).toMatchObject({ id: "SECOND", type: "path", checks: [{ folderExists: true, message: "Missing." }] });
    expect(onPage.steps[0].copy).toBe("[SECOND]");

    const withChecks = PAGES.replace("type: path }", "type: path, checks: [ { writable: true, message: ro } ] }");
    const raw = js(withChecks);
    const field = readPageFields(raw).find((f) => f.id === "TOOLKIT_PATH")!;
    const reused = js(applyEdits(withChecks, copyRecipe({ ...base, field }, raw).builder(new YamlDoc(withChecks))));
    expect(reused.pages[0].blocks[1].field.checks.map((c: any) => Object.keys(c)[0])).toEqual(["writable", "folderExists", "contains"]);
    expect(reused.pages).toHaveLength(1);
    expect(reused.steps[0].when).toBe("TOOLKIT_PATH");
  });
});

describe("plain language sentences", () => {
  const fieldsOf = (text: string) => readPageFields(js(text));
  const fields = fieldsOf(PAGES);

  it("describes the driving example", () => {
    const [s] = readSteps(js(`${PAGES}steps:\n  - { id: copy-toolkit, at: beforeFiles, when: TOOLKIT_PATH, copy: "[TOOLKIT_PATH]", to: "[INSTALLDIR]" }\n`));
    expect(stepSummary(s!, fields, en)).toBe("Copies everything from the folder the user chose (TOOLKIT_PATH) into the install folder. Removed when the product is removed. Only when TOOLKIT_PATH.");
  });

  it("says what is kept, skipped and not replaced", () => {
    const [s] = readSteps(js(`${HEAD}steps:\n  - { id: a, copy: "[INSTALLDIR]\\\\x", to: "[INSTALLDIR]\\\\y", include: [a, b, c], exclude: ["*.pdb"], overwrite: newer, onUninstall: keep }\n`));
    expect(stepSummary(s!, [], en)).toBe("Copies everything from x in the install folder into y in the install folder. Only a, b and c. Skips *.pdb. Replaces only older files. Stays when the product is removed.");
  });

  it("describes the other kinds", () => {
    const steps = readSteps(js(`${HEAD}steps:
  - { id: a, createFolder: "[INSTALLDIR]\\\\data" }
  - { id: b, delete: "[INSTALLDIR]\\\\logs", include: ["*.log"] }
  - { id: c, run: "\${asset:Probe}", arguments: "-Quiet", rollback: undo.ps1 }
  - { id: d, closeApp: Sample.exe }
  - { id: e, writeFile: "[INSTALLDIR]\\\\a.txt", content: x }
`));
    const text = steps.map((s) => stepSummary(s, [], en));
    expect(text[0]).toBe("Creates the folder data in the install folder. Removed with the product when it is empty.");
    expect(text[1]).toBe("Deletes *.log in logs in the install folder. This cannot be undone.");
    expect(text[2]).toBe("Runs the file Probe with -Quiet. Runs undo.ps1 to undo it.");
    expect(text[3]).toBe("Asks Sample.exe to close, and stops it after 10 seconds.");
    expect(text[4]).toBe("Writes the text file a.txt in the install folder. Removed when the product is removed.");
  });

  it("describes checks with the subject and the severity", () => {
    const checks = readChecks([
      { contains: ["bin\\Toolkit.exe", "config\\*.json"], message: "m" },
      { value: "[INSTALLDIR]", freeSpaceMb: 2048, severity: "warning", message: "m" },
      { value: "[PORT]", portFree: true, message: "m" },
    ]);
    expect(checkSummary(checks[0]!, "field", fields, en)).toBe("Checks that this field contains bin\\Toolkit.exe and config\\*.json. Blocks Next until it passes.");
    expect(checkSummary(checks[1]!, "top", fields, en)).toBe("Checks that the drive of the install folder has at least 2 GB free. Only warns; people can continue.");
    expect(checkSummary(checks[2]!, "top", fields, en)).toBe("Checks that the port in the value of PORT is not used by another program. Blocks Next until it passes.");
  });

  it("keeps the entries of contains relative to the checked folder", () => {
    expect(relativeEntry("[TOOLKIT_PATH]\\Info\\Version.xml")).toBe("Info\\Version.xml");
    expect(relativeEntry("\\bin\\Tool.exe")).toBe("bin\\Tool.exe");
    expect(relativeEntry("config\\*.json")).toBe("config\\*.json");
    expect(isRelativeEntry("Info\\Version.xml")).toBe(true);
    expect(["[TOOLKIT_PATH]\\a.xml", "C:\\a.xml", "..\\a.xml", "\\a.xml"].map(isRelativeEntry)).toEqual([false, false, false, false]);
  });

  it("names the field of a field check, and turns it into a general check on the same answer", () => {
    const check = readChecks([{ folderExists: true, message: "m" }])[0]!;
    expect(checkSummary(check, "field", fields, en, 'the folder chosen in "Base Toolkit"')).toBe('Checks that the folder chosen in "Base Toolkit" is an existing folder. Blocks Next until it passes.');
    const text = `${HEAD}pages:\n  - id: toolkit\n    fields:\n      - id: TOOLKIT_PATH\n        type: path\n        checks:\n          - folderExists: true\n            message: m\n`;
    const out = js(apply(text, detachCheck(["pages", 0, "fields", 0, "checks"], 0, "TOOLKIT_PATH", "toolkit")));
    expect(out.pages[0].fields[0].checks).toBeUndefined();
    expect(out.checks).toEqual([{ value: "[TOOLKIT_PATH]", on: "toolkit", folderExists: true, message: "m" }]);
  });

  it("names a place the way a person says it", () => {
    expect(placeLabel("[INSTALLDIR]", fields, en)).toBe("the install folder");
    expect(placeLabel("", fields, en)).toBe("(not set yet)");
    expect(placeLabel("C:\\Data", fields, en)).toBe("C:\\Data");
  });
});

describe("the texts of the page", () => {
  it("has the same keys in English and Hebrew, none empty", () => {
    expect(Object.keys(heSteps).sort()).toEqual(Object.keys(enSteps).sort());
    for (const [key, value] of Object.entries(heSteps)) expect(value, key).not.toBe("");
  });

  it("never uses the dash characters or an exclamation mark", () => {
    for (const [key, value] of [...Object.entries(enSteps), ...Object.entries(heSteps)]) {
      expect(value, key).not.toMatch(/[\u2014\u2013!]/);
    }
  });

  it("uses a verbal noun or a plural for instructions in Hebrew, never the masculine singular imperative", () => {
    const singular = /(^|[\s(])(הוסף|בחר|פתח|הסתר|הצג|הזז|מחק|צמצם|הקלד|הנח|גרור|שנה|לחץ|השתמש|הפעל|כבה|הדלק|סמן|ערוך|כתוב|הזן)(?=[\s.,:;]|$)/;
    expect(Object.entries(heSteps).filter(([, v]) => singular.test(v!.replace(/המשתמש בחר/g, ""))).map(([key, v]) => `${key}: ${v}`)).toEqual([]);
  });

  it("keeps every parameter of an English text in its Hebrew text", () => {
    const params = (s: string) => [...s.matchAll(/\{(\w+)[|}]/g)].map((m) => m[1]).sort();
    for (const [key, value] of Object.entries(enSteps)) expect(params(heSteps[key as keyof typeof heSteps]!), key).toEqual(params(value));
  });

  it("reads in both languages", () => {
    expect(en("steps.add.step")).toBe("Add a step");
    expect(he("nav.steps")).toBe("שלבי ההתקנה");
  });
});

describe("writing a text with braces into a flow mapping", () => {
  it("quotes it so the mapping stays valid", () => {
    const text = `${HEAD}checks:\n  - { value: '[INSTALLDIR]', script: '', message: Failed. }\n`;
    const out = apply(text, (d) => d.set(["checks", 0, "script"], "${asset:Probe}"));
    expect(js(out).checks[0].script).toBe("${asset:Probe}");
    expect(js(out).checks[0].message).toBe("Failed.");
  });
});
