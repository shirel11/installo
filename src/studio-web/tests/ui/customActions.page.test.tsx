// The Custom actions page: the kind switch rewrites the YAML, and only the fields that fit the kind and execute show.
import { act, configure, fireEvent, screen, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it } from "vitest";
import { applyEdits, YamlDoc } from "../../src/doc/yamlDoc";
import { setExecute, switchKind } from "../../src/screens/system/CustomActionsPage";
import { autoExpandMore } from "./helpers";
import { PROJECT, renderWithStub } from "./rpcStub";

configure({ asyncUtilTimeout: 15000 });
const T = 20000;
// eslint-disable-next-line @typescript-eslint/no-explicit-any
const js = (text: string) => new YamlDoc(text).toJS() as Record<string, any>;
const apply = (text: string, build: (d: YamlDoc) => ReturnType<YamlDoc["set"]>) => applyEdits(text, build(new YamlDoc(text)));

beforeEach(() => window.localStorage.clear());

const DOTNET = `customActions:
  - id: Migrate
    dotnet: bin\\Actions.dll
    entry: Acme.Actions.Db.Migrate
    data: "DIR=[INSTALLDIR]"
    impersonate: true
    dotnetVersion: 8
`;

describe("custom action edits", () => {
  it("dotnet to dll keeps the file and the entry, and drops dotnetVersion", () => {
    const out = js(apply(DOTNET, (d) => switchKind(d, 0, "dll"))).customActions[0];
    expect(out).toEqual({ id: "Migrate", dll: "bin\\Actions.dll", entry: "Acme.Actions.Db.Migrate", data: "DIR=[INSTALLDIR]", impersonate: true });
  });
  it("dotnet to setProperty starts empty and drops what a setter cannot have", () => {
    const out = js(apply(DOTNET, (d) => switchKind(d, 0, "setProperty"))).customActions[0];
    expect(out).toEqual({ id: "Migrate", setProperty: "" });
  });
  it("dotnet to exe starts with an empty program", () => {
    const out = js(apply(DOTNET, (d) => switchKind(d, 0, "exe"))).customActions[0];
    expect(out.exe).toBe("");
    expect(out).not.toHaveProperty("dotnet");
    expect(out).not.toHaveProperty("entry");
  });
  it("setProperty to setDirectory keeps the name and drops arguments of another kind", () => {
    const text = "customActions:\n  - id: S\n    setProperty: LOGDIR\n    value: x\n    arguments: y\n";
    expect(js(apply(text, (d) => switchKind(d, 0, "setDirectory"))).customActions[0]).toEqual({ id: "S", setDirectory: "LOGDIR", value: "x" });
  });
  it("immediate removes data and impersonate; leaving immediate removes sequence ui", () => {
    expect(js(apply(DOTNET, (d) => setExecute(d, 0, "immediate"))).customActions[0]).toEqual({ id: "Migrate", dotnet: "bin\\Actions.dll", entry: "Acme.Actions.Db.Migrate", execute: "immediate", dotnetVersion: 8 });
    const ui = "customActions:\n  - id: C\n    exe: a.exe\n    execute: immediate\n    sequence: both\n";
    expect(js(apply(ui, (d) => setExecute(d, 0, ""))).customActions[0]).toEqual({ id: "C", exe: "a.exe" });
  });
});

describe("custom actions page", () => {
  async function open(yaml: string) {
    const h = await renderWithStub(PROJECT(`files: [a/]\n${yaml}`));
    await act(async () => {
      h.store.navigatePage("customActions");
      h.store.setAdvanced(true);
    });
    autoExpandMore();
    await screen.findByRole("heading", { level: 2, name: "Custom actions" }, { timeout: T });
    await act(async () => new Promise((r) => setTimeout(r, 50)));
    autoExpandMore();
    return h;
  }
  const anchors = () => [...document.querySelectorAll("[data-path]")].map((e) => e.getAttribute("data-path")!);

  it("a deferred dotnet action shows its file, entry, data and impersonate, not the sequence", async () => {
    await open(DOTNET);
    const all = anchors();
    expect(all).toEqual(expect.arrayContaining(["customActions.0.id", "customActions.0.dotnet", "customActions.0.entry", "customActions.0.execute", "customActions.0.data", "customActions.0.impersonate", "customActions.0.dotnetVersion", "customActions.0.before", "customActions.0.after", "customActions.0.condition", "customActions.0.feature", "customActions.0.continueOnError", "customActions.0.when"]));
    expect(all).not.toContain("customActions.0.sequence");
    expect(all).not.toContain("customActions.0.value");
    expect(all).not.toContain("customActions.0.duringUpgrade");
  }, 60000);

  it("an immediate dll action shows the sequence; a setter shows its value and no execute; uninstall shows duringUpgrade", async () => {
    await open(`customActions:
  - id: Read
    dll: n.dll
    entry: Read
    execute: immediate
  - id: SetUrl
    setProperty: URL
    value: "https://[HOST]/"
  - id: Cleanup
    exe: c.exe
    when: uninstall
`);
    const all = anchors();
    expect(all).toEqual(expect.arrayContaining(["customActions.0.sequence", "customActions.1.setProperty", "customActions.1.value", "customActions.2.arguments", "customActions.2.duringUpgrade"]));
    for (const p of ["customActions.0.data", "customActions.0.impersonate", "customActions.0.dotnetVersion", "customActions.1.execute", "customActions.1.data", "customActions.1.entry", "customActions.2.entry"]) expect(all).not.toContain(p);
    expect(screen.getByText("A setter always runs right away (immediate), as the user.")).toBeTruthy();
  }, 60000);

  it("choosing another kind in the card rewrites the YAML", async () => {
    const h = await open(DOTNET);
    const kind = screen.getByRole("combobox", { name: /^Kind/ });
    fireEvent.change(kind, { target: { value: "setDirectory" } });
    await waitFor(() => expect(js(h.text()).customActions[0]).toEqual({ id: "Migrate", setDirectory: "" }));
    await waitFor(() => expect(anchors()).toContain("customActions.0.value"));
  }, 60000);
});
