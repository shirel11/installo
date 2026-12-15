import { describe, expect, it } from "vitest";
import { applyEdits, YamlDoc } from "../../src/doc/yamlDoc";

describe("replace with a mapping", () => {
  it("quotes values that would break a one-line flow mapping", () => {
    const text = "outputs:\n  msix: true\n";
    const out = applyEdits(text, new YamlDoc(text).replace(["outputs", "msix"], { publisher: "CN=Acme Ltd, O=Acme Ltd, C=US", name: "a: b" }));
    expect(new YamlDoc(out).toJS()).toEqual({ outputs: { msix: { publisher: "CN=Acme Ltd, O=Acme Ltd, C=US", name: "a: b" } } });
  });
});

describe("a cleared then refilled value", () => {
  it("does not stay quoted after an empty value was written mid-typing", () => {
    let text = "variables:\n  server: dev.example.com   # default\n";
    text = applyEdits(text, new YamlDoc(text).set(["variables", "server"], ""));
    text = applyEdits(text, new YamlDoc(text).set(["variables", "server"], "stage.example.com"));
    expect(text).toBe("variables:\n  server: stage.example.com   # default\n");
  });
});
