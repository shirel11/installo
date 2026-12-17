import { describe, expect, it } from "vitest";
import { YamlDoc, applyEdits } from "../src/doc/yamlDoc";
import { fakeInspectProject } from "../src/host/devHost";
import { validateProject } from "../src/schema/validate";
import { answersFromProject, buildProjectEdits, defaultShortcutLocations, isValidVersion, normalizeVersion, templateOfAppKind, withDefaults, type WizardAnswers } from "../src/screens/wizard";

const blank: WizardAnswers = { template: "wpf", folder: "publish/", name: "", manufacturer: "", scope: "perMachine", shortcut: false, exe: "" };
const yamlOf = (a: WizardAnswers) => {
  const text = applyEdits("", buildProjectEdits("", withDefaults(a)));
  const doc = new YamlDoc(text);
  expect(doc.errors).toEqual([]);
  expect(validateProject(doc.toJS())).toEqual([]);
  return { text, js: doc.toJS() as Record<string, any> };
};

describe("wizard answers from an inspected project", () => {
  const notes = fakeInspectProject("Acme.slnx").projects[1]!;
  const a = answersFromProject(notes, blank);

  it("prefills product, files and shortcuts", () => {
    expect(a).toMatchObject({ name: "Acme Notes", manufacturer: "Acme", version: "1.2.0", folder: "publish/", exe: "AcmeNotes.exe", icon: "AcmeNotes/app.ico", template: "wpf" });
    expect(a.shortcutLocations).toEqual(["desktop", "startMenu"]);
  });

  it("writes files without a target folder, plus desktop and Start menu shortcuts", () => {
    const { js } = yamlOf(a);
    expect(js.files).toEqual([{ source: "publish/", exclude: ["*.pdb"] }]);
    expect(js.files[0]).not.toHaveProperty("target");
    expect(js.shortcuts.map((s: { location: string }) => s.location)).toEqual(["desktop", "startMenu"]);
    expect(js.shortcuts[0]).toMatchObject({ name: "Acme Notes", target: "AcmeNotes.exe", icon: "AcmeNotes/app.ico" });
    // "Launch after install" is written as an ordinary element: a text key, a check box and a finish rule, never the special `launchAfterInstall` key.
    expect(js.ui).not.toHaveProperty("launchAfterInstall");
    expect(js.texts.launch_app).toEqual({ en: "Launch [ProductName]" });
    expect(js.ui.screens.finish.blocks).toEqual([{ part: "resultMessage" }, { field: { id: "LAUNCH_APP", type: "checkbox", label: "${text:launch_app}", default: true } }]);
    expect(js.ui.screens.finish.actions).toEqual([{ on: "next", when: 'LAUNCH_APP = "1"', run: "AcmeNotes.exe" }]);
    expect(js.product).toMatchObject({ name: "Acme Notes", manufacturer: "Acme", version: "1.2.0", icon: "AcmeNotes/app.ico" });
  });

  it("falls back to the assembly name and 1.0.0", () => {
    const p = { ...notes, product: null, company: null, version: null, exeName: null };
    expect(answersFromProject(p, { ...blank, manufacturer: "Mine" })).toMatchObject({ name: "AcmeNotes", manufacturer: "Mine", version: "1.0.0", exe: "AcmeNotes.exe" });
  });
});

describe("wizard defaults and mapping", () => {
  it("Skip wizard: empty answers still make a valid project", () => {
    const { js } = yamlOf(blank);
    expect(js.product).toMatchObject({ name: "My App", manufacturer: "My Company", version: "1.0.0" });
    expect(js.shortcuts).toHaveLength(2);
  });
  it("one shortcut only when one place is checked, none when none", () => {
    expect(yamlOf({ ...blank, name: "X", exe: "X.exe", shortcutLocations: ["startMenu"] }).js.shortcuts).toHaveLength(1);
    expect(yamlOf({ ...blank, name: "X", exe: "X.exe", shortcutLocations: [] }).js).not.toHaveProperty("shortcuts");
  });
  it("custom shortcut name and license", () => {
    const { js } = yamlOf({ ...blank, name: "X", exe: "X.exe", shortcutName: "Open X", license: "LICENSE.rtf" });
    expect(js.shortcuts[0].name).toBe("Open X");
    expect(js.product.license).toBe("LICENSE.rtf");
  });
  it("service and aspnet kinds add services and firewall, no shortcuts by default", () => {
    expect(templateOfAppKind("worker")).toBe("service");
    expect(templateOfAppKind("aspnet")).toBe("aspnet");
    expect(defaultShortcutLocations("service")).toEqual([]);
    const { js } = yamlOf({ ...blank, template: "aspnet", name: "Acme Web", exe: "AcmeWeb.exe", shortcutLocations: [] });
    expect(js.services).toBeTruthy();
    expect(js.firewall).toBeTruthy();
    expect(js).not.toHaveProperty("shortcuts");
  });
  it("version rules", () => {
    expect(normalizeVersion("1.2")).toBe("1.2.0");
    expect(normalizeVersion("2.0.1-beta.3")).toBe("2.0.1");
    expect(normalizeVersion("1.2.3.4")).toBe("1.2.3.4");
    expect(normalizeVersion(null)).toBe("1.0.0");
    expect(normalizeVersion("abc")).toBe("1.0.0");
    expect(isValidVersion("1.2.0")).toBe(true);
    expect(isValidVersion("1.2")).toBe(false);
  });
});
