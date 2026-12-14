import { describe, expect, it } from "vitest";
import { YamlDoc, applyEdits } from "../../src/doc/yamlDoc";
import { validateProject } from "../../src/schema/validate";
import { buildProjectEdits, folderSource, guessName, toExeName, type TemplateId, type WizardAnswers } from "../../src/screens/wizard";

const answers = (template: TemplateId): WizardAnswers => ({ template, folder: "bin\\Release\\AcmeAgent\\publish", name: "Acme Agent", manufacturer: "Acme Ltd", scope: "perMachine", shortcut: true, exe: "AcmeAgent.exe" });

describe("new project wizard", () => {
  for (const tpl of ["wpf", "service", "aspnet", "console"] as TemplateId[]) {
    it(`${tpl}: produces a valid project from an empty file`, () => {
      const edits = buildProjectEdits("", answers(tpl));
      expect(edits).toHaveLength(1);
      const text = applyEdits("", edits);
      const doc = new YamlDoc(text);
      expect(doc.errors).toEqual([]);
      expect(validateProject(doc.toJS())).toEqual([]);
      expect(text).toMatch(/^schemaVersion: 1\nproduct:\n/);
      expect(text).toContain("source: bin/Release/AcmeAgent/publish/");
    });
  }
  it("keeps comments that are already in the file", () => {
    const text = "# my project\n# keep me\n";
    const out = applyEdits(text, buildProjectEdits(text, answers("wpf")));
    expect(out.startsWith(text)).toBe(true);
    expect(new YamlDoc(out).get(["product", "name"])).toBe("Acme Agent");
  });
  it("works on a CRLF file and keeps the line ending", () => {
    const text = "# header\r\n";
    const out = applyEdits(text, buildProjectEdits(text, answers("service")));
    expect(out.replace(/\r\n/g, "")).not.toMatch(/[\r\n]/);
    expect(new YamlDoc(out).get(["services", 0, "name"])).toBe("AcmeAgent");
  });
  it("service and aspnet templates add the matching sections, the desktop one a shortcut", () => {
    const get = (t: TemplateId) => new YamlDoc(applyEdits("", buildProjectEdits("", answers(t)))).toJS() as Record<string, unknown>;
    expect(get("wpf").shortcuts).toBeTruthy();
    expect(get("service").services).toBeTruthy();
    expect(get("aspnet").firewall).toBeTruthy();
    expect(get("console").environment).toBeTruthy();
  });
  it("helpers", () => {
    expect(folderSource("")).toBe("publish/");
    expect(folderSource("a\\b\\")).toBe("a/b/");
    expect(guessName("src/AcmeAgent/bin/Release/publish")).toBe("Acme Agent");
    expect(toExeName("Acme Agent")).toBe("AcmeAgent.exe");
  });
});
