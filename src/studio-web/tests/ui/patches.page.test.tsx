// The "Patches, transforms and modules" page: patch, transforms and module, plus merge module configuration and the MSIX options.
import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it } from "vitest";
import { stringify } from "yaml";
import { pageOfCode, pageOfPath, type PageId } from "../../src/doc/nav";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { autoExpandMore } from "./helpers";
import { PROJECT, renderWithStub } from "./rpcStub";
import schema from "../../../../schema/installo.schema.json";

type Schema = Record<string, any>; // eslint-disable-line @typescript-eslint/no-explicit-any
type Harness = Awaited<ReturnType<typeof renderWithStub>>;

const root = schema as unknown as Schema;
const docOf = (text: string) => new YamlDoc(text);
const T = 20000;

beforeEach(() => window.localStorage.clear());

async function open(h: Harness, page: PageId, advanced = false) {
  await act(async () => {
    h.store.navigatePage(page);
    if (advanced) h.store.setAdvanced(true);
  });
  if (advanced) autoExpandMore();
  await screen.findAllByRole("heading", { level: 2 }, { timeout: T });
}

async function fill(scope: HTMLElement, label: string | RegExp, value: string) {
  const box = await within(scope).findByRole("textbox", { name: label }, { timeout: T });
  await userEvent.clear(box);
  await userEvent.type(box, value);
  await userEvent.tab();
}

const anchors = () => [...document.querySelectorAll("[data-path]")].map((e) => e.getAttribute("data-path")!);
const has = (all: string[], exp: string) => all.some((p) => p === exp || p.startsWith(`${exp}.`));

describe("patches page in the navigation", () => {
  it("owns patch, transforms and module, and the transform and patch codes", () => {
    expect(pageOfPath(["patch", "baselines"])).toBe("patches");
    expect(pageOfPath(["transforms", 0, "name"])).toBe("patches");
    expect(pageOfPath(["module", "id"])).toBe("patches");
    expect(pageOfCode("INS6150")).toBe("patches");
    expect(pageOfCode("INS6201")).toBe("patches");
    expect(pageOfCode("INS6101")).toBe("upgrades");
    expect(pageOfCode("INS6401")).toBe("outputs");
  });
});

describe("Patch section", () => {
  it("builds a patch: baselines, classification, and supersede off", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "patches");
    const section = await screen.findByRole("region", { name: "Patch (MSP)" }, { timeout: T });
    await userEvent.click(within(section).getByRole("button", { name: "Build a patch" }));
    await waitFor(() => expect(docOf(h.text()).get(["patch"])).toEqual({ baselines: [] }));
    await fill(section, /^Earlier MSIs/, "releases/a.msi, releases/b.msi");
    await waitFor(() => expect(docOf(h.text()).get(["patch", "baselines"])).toEqual(["releases/a.msi", "releases/b.msi"]));
    await userEvent.selectOptions(within(section).getByRole("combobox", { name: /^Classification/ }), "Hotfix");
    await waitFor(() => expect(docOf(h.text()).get(["patch", "classification"])).toBe("Hotfix"));
    await userEvent.click(within(section).getByRole("checkbox", { name: "Replaces earlier patches of the family" }));
    await waitFor(() => expect(docOf(h.text()).get(["patch", "supersede"])).toBe(false));
    await userEvent.click(within(section).getByRole("button", { name: "Remove the patch" }));
    await waitFor(() => expect(docOf(h.text()).has(["patch"])).toBe(false));
  }, 60000);
});

describe("Transforms section", () => {
  it("adds a transform with a property, a feature state, a registry value and a disabled file", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "patches");
    await userEvent.click(await screen.findByRole("button", { name: "Add a transform" }, { timeout: T }));
    const card = await screen.findByRole("group", { name: "Transform 1" }, { timeout: T });
    await fill(card, /^Name/, "corp");
    await waitFor(() => expect(docOf(h.text()).get(["transforms", 0, "name"])).toBe("corp"));
    const named = await screen.findByRole("group", { name: "corp.mst" }, { timeout: T });
    await userEvent.selectOptions(within(named).getByRole("combobox", { name: /^Applies to/ }), "Any version of the product");
    await waitFor(() => expect(docOf(h.text()).get(["transforms", 0, "appliesTo"])).toBe("family"));

    await userEvent.click(within(named).getByRole("button", { name: "Add a property" }));
    await waitFor(() => expect(docOf(h.text()).get(["transforms", 0, "properties"])).toEqual({ PROPERTY: "" }));
    const prop = await within(named).findByRole("group", { name: "PROPERTY" });
    await fill(prop, /^Property/, "ARPNOREPAIR");
    await fill(await within(named).findByRole("group", { name: "ARPNOREPAIR" }), /^Value/, "1");
    await waitFor(() => expect(docOf(h.text()).get(["transforms", 0, "properties"])).toEqual({ ARPNOREPAIR: "1" }));

    await userEvent.click(within(named).getByRole("button", { name: "Add a feature" }));
    await fill(await within(named).findByRole("group", { name: "Feature" }), /^State/, "off");
    await waitFor(() => expect(docOf(h.text()).get(["transforms", 0, "features"])).toEqual({ Feature: "off" }));

    await userEvent.click(within(named).getByRole("button", { name: "Add a value to set" }));
    const reg = await within(named).findByRole("group", { name: "Registry value 1" });
    await fill(reg, /^Key/, "Software\\Acme");
    await waitFor(() => expect(docOf(h.text()).get(["transforms", 0, "registry", "set", 0])).toEqual({ root: "HKLM", key: "Software\\Acme" }));

    await fill(named, /^Files not to install/, "bin\\helper.exe");
    await waitFor(() => expect(docOf(h.text()).get(["transforms", 0, "files", "disable"])).toEqual(["bin\\helper.exe"]));
  }, 60000);

  it("every schema key of patch, transforms and module has a field", async () => {
    const doc = {
      patch: { baselines: ["a.msi"], output: "x.msp", family: "F", sequence: "1.0", supersede: false, classification: "Hotfix", alignProductCode: true, allowRemoval: false, displayName: "d", description: "d", moreInfoUrl: "https://x" },
      transforms: [
        {
          name: "corp",
          appliesTo: "any",
          properties: { A: "1" },
          features: { F: "off" },
          registry: { set: [{ root: "HKLM", key: "k", name: "n", value: "v" }], remove: [{ root: "HKLM", key: "k", name: "n" }] },
          shortcuts: { remove: ["S"] },
          files: { disable: ["f"] },
        },
      ],
      module: { id: "M", guid: "2C7B9E14-6A3D-4F58-9B21-D4E6F8A0C135", version: "1.0.0", manufacturer: "B", description: "d", language: 0, dependencies: [{ id: "D", language: 0, version: "1" }], exclusions: [{ id: "E", language: 0, minVersion: "1", maxVersion: "2" }] },
    };
    const h = await renderWithStub(PROJECT(`files: [a/]\n${stringify(doc)}`));
    await open(h, "patches", true);
    await act(async () => new Promise((r) => setTimeout(r, 50)));
    autoExpandMore();
    const all = anchors();
    const props = (s: Schema) => Object.keys(s.properties);
    const expected = [
      ...props(root.properties.patch).map((k) => `patch.${k}`),
      ...["name", "appliesTo", "properties", "features", "shortcuts.remove", "files.disable"].map((k) => `transforms.0.${k}`),
      ...["root", "key", "name", "value"].map((k) => `transforms.0.registry.set.0.${k}`),
      // A value to remove has no value: the name decides.
      ...["root", "key", "name"].map((k) => `transforms.0.registry.remove.0.${k}`),
      ...props(root.properties.module).filter((k) => k !== "dependencies" && k !== "exclusions").map((k) => `module.${k}`),
      ...["id", "language", "version"].map((k) => `module.dependencies.0.${k}`),
      ...["id", "language", "minVersion", "maxVersion"].map((k) => `module.exclusions.0.${k}`),
    ];
    expect(expected.filter((p) => !has(all, p))).toEqual([]);
    expect(screen.getAllByText(/cannot have this section/).length).toBeGreaterThan(0);
  }, 60000);
});

describe("Module section", () => {
  it("starts a merge module with a new GUID and the product manufacturer, and stops it", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "patches");
    const section = await screen.findByRole("region", { name: "Merge module (MSM)" }, { timeout: T });
    await userEvent.click(within(section).getByRole("button", { name: "Build a merge module instead of an MSI" }));
    await waitFor(() => expect(docOf(h.text()).get(["module", "manufacturer"])).toBe("B"));
    expect(String(docOf(h.text()).get(["module", "guid"]))).toMatch(/^[0-9A-F-]{36}$/i);
    expect(within(section).getByText(/This YAML builds a merge module/)).toBeInTheDocument();
    await userEvent.click(within(section).getByRole("button", { name: "Stop building a merge module" }));
    await waitFor(() => expect(docOf(h.text()).has(["module"])).toBe(false));
  }, 60000);
});

describe("merge module configuration and MSIX options", () => {
  it("edits the configuration of a merge module", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\nmergeModules:\n  - file: m.msm\n    configuration:\n      Mode: fast\n"));
    await open(h, "files", true);
    await waitFor(() => expect(anchors()).toEqual(expect.arrayContaining(["mergeModules.0.configuration.Mode"])), { timeout: T });
    await fill(await screen.findByRole("group", { name: "Mode" }, { timeout: T }), /^Value/, "slow");
    await waitFor(() => expect(docOf(h.text()).get(["mergeModules", 0, "configuration"])).toEqual({ Mode: "slow" }));
  }, 60000);

  it("every MSIX option has a field", async () => {
    const msix = root.$defs.outputs.properties.msix.oneOf[1];
    const h = await renderWithStub(PROJECT("files: [a/]\noutputs:\n  msix:\n    publisher: CN=B\n    layout: root\n    bundle: [a.msix]\n    appInstaller:\n      uri: https://x/a.appinstaller\n"));
    await open(h, "outputs", true);
    await act(async () => new Promise((r) => setTimeout(r, 50)));
    autoExpandMore();
    const all = anchors();
    const expected = [
      ...Object.keys(msix.properties).filter((k) => k !== "appInstaller").map((k) => `outputs.msix.${k}`),
      ...Object.keys(msix.properties.appInstaller.properties).map((k) => `outputs.msix.appInstaller.${k}`),
    ];
    expect(expected.filter((p) => !has(all, p))).toEqual([]);
    await userEvent.selectOptions(screen.getByRole("combobox", { name: /^Where the files go/ }), "VFS, at the usual install path (default)");
    await waitFor(() => expect(docOf(h.text()).has(["outputs", "msix", "layout"])).toBe(false));
  }, 60000);
});
