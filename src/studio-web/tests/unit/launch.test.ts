import { describe, expect, it } from "vitest";
import { applyEdits, YamlDoc } from "../../src/doc/yamlDoc";
import { launchPathOf, launchValue, readLaunch, setLaunch } from "../../src/designer/launch";
import { validateProject } from "../../src/schema/validate";

const BASE = `product:
  name: A
  manufacturer: M
  version: 1.0.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
files: [a/]
`;
const edit = (text: string, patch: Parameters<typeof setLaunch>[1]) => {
  const d = new YamlDoc(text);
  return applyEdits(text, setLaunch(readLaunch(d.get(["ui", "launchAfterInstall"])), patch)(d));
};
const launchOf = (text: string) => new YamlDoc(text).get(["ui", "launchAfterInstall"]);

describe("ui.launchAfterInstall", () => {
  it("reads the short string and the object form", () => {
    expect(readLaunch("bin/App.exe")).toEqual({ path: "bin/App.exe", checked: true, text: "", when: "", object: false });
    expect(readLaunch({ path: "bin/App.exe", checked: false, text: "Open now", when: 'OPEN = "1"' })).toEqual({ path: "bin/App.exe", checked: false, text: "Open now", when: 'OPEN = "1"', object: true });
    expect(readLaunch({ path: "x" }).checked).toBe(true);
    expect(readLaunch(undefined).path).toBe("");
    expect(launchPathOf("x")).toEqual(["ui", "launchAfterInstall"]);
    expect(launchPathOf({ path: "x" })).toEqual(["ui", "launchAfterInstall", "path"]);
  });

  it("writes the short string while everything is the default, and the object only with what differs", () => {
    expect(launchValue({ path: "a.exe", checked: true, text: "", when: "" })).toBe("a.exe");
    expect(launchValue({ path: "", checked: true, text: "", when: "" })).toBeUndefined();
    expect(launchValue({ path: "a.exe", checked: false, text: "", when: "" })).toEqual({ path: "a.exe", checked: false });
    expect(launchValue({ path: "a.exe", checked: true, text: "Go", when: "X" })).toEqual({ path: "a.exe", text: "Go", when: "X" });
  });

  it("turns the string into the object and back, as valid YAML", () => {
    const start = `${BASE}ui:\n  launchAfterInstall: bin/App.exe\n`;
    const unchecked = edit(start, { checked: false });
    expect(launchOf(unchecked)).toEqual({ path: "bin/App.exe", checked: false });
    expect(validateProject(new YamlDoc(unchecked).toJS())).toEqual([]);
    const text = edit(unchecked, { text: "Open ${text:openNow}" });
    expect(launchOf(text)).toEqual({ path: "bin/App.exe", checked: false, text: "Open ${text:openNow}" });
    const when = edit(text, { when: 'OPEN_NOW = "1"' });
    expect(launchOf(when)).toEqual({ path: "bin/App.exe", checked: false, text: "Open ${text:openNow}", when: 'OPEN_NOW = "1"' });
    // Everything default again: the short string is back.
    const back = edit(edit(edit(when, { when: "" }), { text: "" }), { checked: true });
    expect(launchOf(back)).toBe("bin/App.exe");
    expect(back).toBe(start);
  });

  it("creates the setting when there is none, and removes it with the last path", () => {
    expect(launchOf(edit(`${BASE}ui:\n  style: modern\n`, { path: "a.exe" }))).toBe("a.exe");
    expect(launchOf(edit(`${BASE}`, { path: "a.exe", checked: false }))).toEqual({ path: "a.exe", checked: false });
    const removed = edit(`${BASE}ui:\n  launchAfterInstall: a.exe\n`, { path: "" });
    expect(launchOf(removed)).toBeUndefined();
  });
});
