import { describe, expect, it } from "vitest";
import sample from "../../../../samples/basic/installo.yaml?raw";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { TOPICS, TOPIC_OF_KEY, readProject, summarize, topicOfPath } from "../../src/doc/model";
import { fieldInfo, rootSchema, schemaAt } from "../../src/schema";
import { validateField, validateProject } from "../../src/schema/validate";
import { offsetAt } from "../../src/state/problems";
import { searchModel } from "../../src/shell/search";

describe("schema validator", () => {
  it("accepts the sample project", () => {
    expect(validateProject(new YamlDoc(sample).toJS())).toEqual([]);
  });
  it("reports missing required keys at the missing path", () => {
    const issues = validateProject({ product: { name: "A" } });
    expect(issues.map((i) => i.path.join("."))).toEqual(expect.arrayContaining(["files", "product.manufacturer", "product.version", "product.upgradeCode"]));
  });
  it("reports unknown keys, wrong types and bad enums", () => {
    const issues = validateProject({ product: { name: 5, manufacturer: "A", version: "1.0.0", upgradeCode: "x", bogus: 1 }, files: ["a"], scope: "nope" });
    const keys = issues.map((i) => `${i.path.join(".")}:${i.key}`);
    expect(keys).toEqual(expect.arrayContaining(["product.name:type", "product.bogus:unknownKey", "product.upgradeCode:pattern", "scope:enum"]));
  });
  it("validates a field draft against its own schema", () => {
    expect(validateField(["product", "version"], "1.4.0")).toEqual([]);
    expect(validateField(["product", "version"], "1.x")[0]?.key).toBe("pattern");
    expect(validateField(["product", "version"], "from-assembly")).toEqual([]);
    expect(validateField(["product", "name"], "")[0]?.key).toBe("empty");
    expect(validateField(["product", "upgradeCode"], "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93")).toEqual([]);
  });
  it("picks the matching branch of oneOf (shorthand string or object)", () => {
    expect(validateProject({ product: { name: "A", manufacturer: "B", version: "1.0.0", upgradeCode: "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93" }, files: ["a/", { source: "b/" }, { target: "x" }] }).map((i) => i.path.join("."))).toEqual(["files.2.source"]);
  });
  it("resolves schema nodes by path", () => {
    expect(schemaAt(["files", 0, "source"])?.type).toBe("string");
    expect(schemaAt(["shortcuts", 2, "location"])?.enum).toContain("desktop");
    expect(fieldInfo(["product", "upgradeCode"])?.required).toBe(true);
    expect(fieldInfo(["product", "nope"])).toBeUndefined();
  });
});

describe("read model, search and offsets", () => {
  it("reads the sample", () => {
    const p = readProject(new YamlDoc(sample).toJS());
    expect(p.hasProject).toBe(true);
    expect(p.product.name).toBe("Acme Agent");
    expect(p.files).toHaveLength(2);
    expect(p.files[0]).toMatchObject({ source: "publish/", exclude: ["*.pdb"], shorthand: false });
    expect(p.shortcuts[0]?.name).toBe("Acme Agent Console");
  });
  it("is forgiving about wrong shapes", () => {
    const p = readProject({ product: 5, files: [1, null, "x/", { exclude: "*.tmp" }], shortcuts: "no" });
    expect(p.hasProject).toBe(false);
    expect(p.files.map((f) => f.source)).toEqual(["", "", "x/", ""]);
    expect(p.files[3]).toMatchObject({ exclude: ["*.tmp"], excludeIsString: true });
    expect(p.shortcuts).toEqual([]);
    expect(readProject(undefined).hasProject).toBe(false);
  });
  it("maps paths to topics", () => {
    expect(topicOfPath(["files", 0])).toBe("files");
    expect(topicOfPath(["registry"])).toBe("registry");
    expect(topicOfPath(["environment", 0])).toBe("registry");
    expect(topicOfPath(["signing"])).toBe("build");
    expect(topicOfPath([])).toBe("product");
  });
  it("maps every top-level schema property to a topic, and nothing else", () => {
    const keys = Object.keys(rootSchema.properties ?? {});
    expect(keys.filter((k) => !(k in TOPIC_OF_KEY))).toEqual([]);
    expect(Object.keys(TOPIC_OF_KEY).filter((k) => !keys.includes(k))).toEqual([]);
    for (const k of keys) expect(TOPICS).toContain(topicOfPath([k]));
    expect(topicOfPath(["scripts", 0])).toBe("behavior");
    expect(topicOfPath(["iniFiles", 0, "file"])).toBe("behavior");
    expect(topicOfPath(["eventLogs"])).toBe("behavior");
    expect(topicOfPath(["upgrade", "baseline"])).toBe("behavior");
    expect(topicOfPath(["iis", "sites"])).toBe("services");
    expect(topicOfPath(["variables", "server"])).toBe("values");
    expect(topicOfPath(["assets", "logo"])).toBe("values");
    expect(topicOfPath(["texts", "greeting"])).toBe("experience");
    expect(topicOfPath(["profiles", "prod", "server"])).toBe("build");
    expect(topicOfPath(["expect", 0])).toBe("build");
  });
  it("summarizes topics that have no editor yet", () => {
    const rows = summarize(readProject(new YamlDoc(sample).toJS()).raw, "services");
    expect(rows[0]).toMatchObject({ label: "AcmeService".replace("AcmeService", "AcmeAgent"), path: ["services", 0] });
  });
  it("global search finds keys and values anywhere", () => {
    const raw = readProject(new YamlDoc(sample).toJS()).raw;
    expect(searchModel(raw, "delayedauto").map((h) => h.label)).toContain("services[0].start");
    expect(searchModel(raw, "upgradeCode")[0]?.path).toEqual(["product", "upgradeCode"]);
    expect(searchModel(raw, "")).toEqual([]);
  });
  it("offsetAt follows LF, CRLF and CR lines", () => {
    expect(offsetAt("ab\ncd", 1, 1)).toBe(4);
    expect(offsetAt("ab\r\ncd", 1, 1)).toBe(5);
    expect(offsetAt("ab\rcd", 1, 0)).toBe(3);
    expect(offsetAt("ab\ncd", 0, 99)).toBe(2);
  });
});
