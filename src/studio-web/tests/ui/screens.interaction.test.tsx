import { act, fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { renderStudio } from "./helpers";

const docOf = (text: string) => new YamlDoc(text);

describe("shell", () => {
  it("shows navigation topics with problem badges, landmarks and the status bar", async () => {
    await renderStudio({ text: "product:\n  name: X\n  version: bad\nfiles: []\n" });
    expect(screen.getByRole("navigation", { name: "Project sections" })).toBeInTheDocument();
    expect(screen.getByRole("main")).toBeInTheDocument();
    expect(screen.getByRole("complementary")).toBeInTheDocument();
    expect(screen.getByRole("banner")).toBeInTheDocument();
    expect(screen.getByRole("contentinfo")).toBeInTheDocument();
    expect(screen.getByRole("region", { name: "Problems" })).toBeInTheDocument();
    const productBtn = screen.getByRole("button", { name: /Product/ });
    expect(productBtn).toHaveAttribute("aria-current", "page");
    expect(within(productBtn).getByLabelText(/problems/)).toBeInTheDocument();
  });

  it("announces the problem count in a polite live region", async () => {
    await renderStudio({ text: "product:\n  name: X\n  version: bad\nfiles: []\n" });
    const status = screen.getAllByRole("status").find((n) => /problems/.test(n.textContent ?? ""))!;
    expect(status).toHaveAttribute("aria-live", "polite");
    expect(status.textContent).toMatch(/\d+ problems/);
  });

  it("a problem click goes to its screen and focuses the field", async () => {
    const h = await renderStudio({ text: "product:\n  name: X\n  manufacturer: M\n  version: bad\n  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93\nfiles: [a/]\n" });
    await act(async () => h.store.navigate("files"));
    const list = screen.getByRole("list", { name: "List of problems" });
    await userEvent.click(within(list).getByText(/Use the form 1\.4\.0/));
    await waitFor(() => expect(h.store.getState().screen).toBe("product"));
    await waitFor(() => expect(document.activeElement?.closest("[data-path]")?.getAttribute("data-path")).toBe("product.version"));
  });

  it("a host diagnostic is listed and maps to a field", async () => {
    const h = await renderStudio();
    // push a diagnostic through the notification channel
    await act(async () => {
      (h.host as unknown as { emit(m: unknown): void }).emit({ type: "notification", method: "textDocument/publishDiagnostics", params: { diagnostics: [{ range: { start: { line: 4, character: 2 }, end: { line: 4, character: 6 } }, severity: 2, code: "INS5101", message: "Not signed." }] } });
    });
    await waitFor(() => expect(screen.getByText("INS5101")).toBeInTheDocument());
    const p = h.store.getState().problems.find((x) => x.code === "INS5101")!;
    expect(p.severity).toBe("warning");
    expect(p.path).toEqual(["product", "name"]);
  });

  it("Ctrl+K and Ctrl+Shift+P open the command palette; Enter runs the first match", async () => {
    const h = await renderStudio();
    fireEvent.keyDown(window, { key: "k", ctrlKey: true });
    const box = await screen.findByRole("combobox", { name: "Type a command or search the project" });
    await userEvent.type(box, "go to shortcuts");
    await userEvent.keyboard("{Enter}");
    await waitFor(() => expect(h.store.getState().screen).toBe("shortcuts"));
    fireEvent.keyDown(window, { key: "P", ctrlKey: true, shiftKey: true });
    expect(await screen.findByRole("combobox", { name: "Type a command or search the project" })).toBeInTheDocument();
  });

  it("the palette lists every screen and searches the project model", async () => {
    const h = await renderStudio();
    await act(async () => h.store.setPalette(true));
    const box = await screen.findByRole("combobox", { name: "Type a command or search the project" });
    // Waits for the list: under load the options can render a tick after the box.
    await waitFor(() => {
      const options = screen.getAllByRole("option").map((o) => o.textContent);
      for (const s of ["Start", "Product", "Files", "Shortcuts", "Registry", "Services", "Experience", "Behavior", "Build"]) expect(options.some((o) => o?.includes(`Go to ${s}`))).toBe(true);
    });
    await userEvent.type(box, "delayedAuto");
    await userEvent.keyboard("{Enter}");
    await waitFor(() => expect(h.store.getState().screen).toBe("services"));
  });

  it("switches to Hebrew with right-to-left layout and Hebrew labels", async () => {
    const h = await renderStudio({ locale: "he" });
    expect(document.documentElement.dir).toBe("rtl");
    expect(screen.getByRole("navigation", { name: "חלקי הפרויקט" })).toBeInTheDocument();
    await act(async () => h.store.setLocale("en"));
    expect(document.documentElement.dir).toBe("ltr");
  });

  it("YAML view shows the text read only, with line numbers", async () => {
    const h = await renderStudio();
    await act(async () => h.store.setViewMode("yaml"));
    expect(screen.getByLabelText("installo.yaml text (read only)")).toHaveTextContent("name: Acme Agent");
  });
});

describe("Product screen", () => {
  it("typing a name edits only that value in the document", async () => {
    const h = await renderStudio();
    const before = h.text();
    const input = screen.getByRole("textbox", { name: /Product name/ });
    await userEvent.clear(input);
    await userEvent.type(input, "Acme Pro");
    fireEvent.blur(input);
    await waitFor(() => expect(h.text().split(/\r?\n/).filter((l) => /^ {2}name:/.test(l))).toEqual(["  name: Acme Pro"]));
    expect(h.text().replace("name: Acme Pro", "name: Acme Agent")).toBe(before);
  });

  it("validates the version live and shows a plain message", async () => {
    await renderStudio();
    const input = screen.getByRole("textbox", { name: /^Version/ });
    await userEvent.clear(input);
    await userEvent.type(input, "1.x");
    expect(await screen.findByText(/Use the form 1\.4\.0/)).toBeInTheDocument();
  });

  it("From assembly writes from-assembly", async () => {
    const h = await renderStudio();
    await userEvent.click(screen.getByRole("button", { name: "From assembly" }));
    await waitFor(() => expect(docOf(h.text()).get(["product", "version"])).toBe("from-assembly"));
  });

  it("scope cards write scope in schema order, language uses a number", async () => {
    const h = await renderStudio({ text: "product:\n  name: A\n  manufacturer: B\n  version: 1.0.0\n  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93\nfiles:\n  - a/\n" });
    await userEvent.click(screen.getByRole("radio", { name: /Only the current user/ }));
    await waitFor(() => expect(docOf(h.text()).get(["scope"])).toBe("perUser"));
    expect(h.text().indexOf("scope:")).toBeLessThan(h.text().indexOf("files:"));
    await userEvent.selectOptions(screen.getByRole("combobox", { name: /Installer language/ }), "1037");
    await waitFor(() => expect(docOf(h.text()).get(["product", "language"])).toBe(1037));
  });

  it("advanced section is collapsed until asked for; the upgrade code warning is there; generate asks twice", async () => {
    const h = await renderStudio();
    const adv = screen.getByRole("button", { name: "Advanced" });
    expect(adv).toHaveAttribute("aria-expanded", "false");
    expect(screen.queryByText(/Never change the upgrade code/)).toBeNull();
    await userEvent.click(adv);
    expect(screen.getByText(/Never change the upgrade code/)).toBeVisible();
    const old = docOf(h.text()).get(["product", "upgradeCode"]);
    await userEvent.click(screen.getByRole("button", { name: "Generate new" }));
    const confirm = await screen.findByRole("button", { name: "Replace the code" });
    expect(confirm).toBeDisabled();
    await userEvent.click(await screen.findByRole("checkbox"));
    await userEvent.click(confirm);
    await waitFor(() => expect(docOf(h.text()).get(["product", "upgradeCode"])).not.toBe(old));
    expect(String(docOf(h.text()).get(["product", "upgradeCode"]))).toMatch(/^[0-9A-F]{8}(-[0-9A-F]{4}){3}-[0-9A-F]{12}$/);
  });

  it("a missing upgrade code is generated at once, without a warning dialog", async () => {
    const h = await renderStudio({ text: "product:\n  name: A\n  manufacturer: B\n  version: 1.0.0\nfiles:\n  - a/\n" });
    expect(screen.getByRole("button", { name: "Advanced" })).toHaveAttribute("aria-expanded", "true"); // forced open by the problem
    await userEvent.click(screen.getByRole("button", { name: "Generate new" }));
    await waitFor(() => expect(String(docOf(h.text()).get(["product", "upgradeCode"]))).toMatch(/^[0-9A-F-]{36}$/));
  });

  it("comments in the file survive field edits", async () => {
    const text = "# keep this\nproduct:\n  name: A # the name\n  manufacturer: B\n  version: 1.0.0\n  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93\nfiles:\n  - a/\n";
    const h = await renderStudio({ text });
    const input = screen.getByRole("textbox", { name: /Product name/ });
    await userEvent.clear(input);
    await userEvent.type(input, "B2");
    fireEvent.blur(input);
    await waitFor(() => expect(h.text()).toContain("name: B2 # the name"));
    expect(h.text().startsWith("# keep this\n")).toBe(true);
  });
});

describe("Files screen", () => {
  it("shows the real install path and the rules in the target tree", async () => {
    const h = await renderStudio();
    await act(async () => h.store.navigate("files"));
    expect(screen.getAllByText(/Install folder/).length).toBeGreaterThan(0);
    expect(screen.getByText(/C:\\Program Files\\Acme\\Agent/)).toBeInTheDocument();
    expect(screen.getAllByText("publish/").length).toBeGreaterThan(0);
  });

  it("picking a folder adds a source; dropping it on the install folder adds a rule", async () => {
    const h = await renderStudio({ text: "product:\n  name: A\n  manufacturer: B\n  version: 1.0.0\n  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93\nfiles:\n  - first/\n" });
    await act(async () => h.store.navigate("files"));
    await userEvent.click(screen.getByRole("button", { name: "Add folder..." }));
    await waitFor(() => expect(h.store.getState().pickedSources).toContain("assets/"));
    const targetTree = screen.getAllByRole("tree")[1]!;
    const root = within(targetTree).getAllByRole("treeitem")[0]!;
    const data: Record<string, string> = { "text/plain": "assets/" };
    fireEvent.drop(root, { dataTransfer: { getData: (k: string) => data[k] ?? "" } });
    await waitFor(() => expect(docOf(h.text()).get(["files", 1, "source"])).toBe("assets/"));
  });

  it("the Add button gives a keyboard way to place a source into a subfolder", async () => {
    const h = await renderStudio({ text: "product:\n  name: A\n  manufacturer: B\n  version: 1.0.0\n  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93\nfiles:\n  - a/\n  - source: b/\n    target: sub\n" });
    await act(async () => h.store.navigate("files"));
    await userEvent.hover(screen.getAllByRole("treeitem")[0]!);
    const btn = (await screen.findAllByRole("button", { name: /Add a\/ to/ }))[0]!;
    await userEvent.click(btn);
    await userEvent.click(await screen.findByRole("menuitem", { name: "sub" }));
    await waitFor(() => expect(docOf(h.text()).get(["files", 2])).toEqual({ source: "a/", target: "sub" }));
  });

  it("selecting a rule lets you add and remove exclusions without touching other text", async () => {
    const h = await renderStudio();
    await act(async () => h.store.navigate("files"));
    await userEvent.click(within(screen.getAllByRole("tree")[1]!).getAllByText("publish/")[0]!);
    await userEvent.type(await screen.findByRole("textbox", { name: "Add exclusion" }), "*.log{Enter}");
    await waitFor(() => expect(docOf(h.text()).get(["files", 0, "exclude"])).toEqual(["*.pdb", "*.log"]));
    await userEvent.click(screen.getByRole("button", { name: "Remove the exclusion *.pdb" }));
    await waitFor(() => expect(docOf(h.text()).get(["files", 0, "exclude"])).toEqual(["*.log"]));
    expect(await screen.findByText(/needs the Installo language server/)).toBeInTheDocument();
  });

  it("a shorthand rule becomes a full rule when a target is set", async () => {
    const h = await renderStudio({ text: "product:\n  name: A\n  manufacturer: B\n  version: 1.0.0\n  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93\nfiles:\n  - app/\n" });
    await act(async () => h.store.navigate("files"));
    await userEvent.click(screen.getAllByText("app/").at(-1)!);
    const target = await screen.findByLabelText("Target subfolder");
    await userEvent.type(target, "bin");
    fireEvent.blur(target);
    await waitFor(() => expect(docOf(h.text()).get(["files", 0])).toEqual({ source: "app/", target: "bin" }));
  });

  it("empty state offers one action", async () => {
    const h = await renderStudio({ text: "product:\n  name: A\n  manufacturer: B\n  version: 1.0.0\n  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93\n" });
    await act(async () => h.store.navigate("files"));
    await userEvent.click(screen.getByRole("button", { name: "Add the publish folder" }));
    await waitFor(() => expect(docOf(h.text()).get(["files", 0, "source"])).toBe("publish/"));
  });
});

describe("Shortcuts screen", () => {
  it("shows cards with a preview, adds, moves and removes", async () => {
    const h = await renderStudio();
    await act(async () => h.store.navigate("shortcuts"));
    expect(screen.getByRole("img", { name: /Preview: Acme Agent Console In the Start menu/ })).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Add a shortcut" }));
    await waitFor(() => expect(docOf(h.text()).get(["shortcuts"])).toHaveLength(2));
    await userEvent.click(screen.getAllByRole("button", { name: "Move up" })[1]!);
    await waitFor(() => expect(docOf(h.text()).get(["shortcuts", 0, "name"])).toBe("Acme Agent"));
    await userEvent.click(screen.getAllByRole("button", { name: "Remove shortcut" })[0]!);
    await waitFor(() => expect(docOf(h.text()).get(["shortcuts"])).toHaveLength(1));
  });

  it("empty state with one primary action creates the first shortcut", async () => {
    const h = await renderStudio({ text: "product:\n  name: A\n  manufacturer: B\n  version: 1.0.0\n  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93\nfiles:\n  - source: app/App.exe\n" });
    await act(async () => h.store.navigate("shortcuts"));
    await userEvent.click(screen.getByRole("button", { name: "Create a shortcut to the main file" }));
    await waitFor(() => expect(docOf(h.text()).get(["shortcuts", 0, "target"])).toBe("App.exe"));
  });

  it("location select validates against the schema enum", async () => {
    const h = await renderStudio();
    await act(async () => h.store.navigate("shortcuts"));
    await userEvent.selectOptions(screen.getByRole("combobox", { name: /Where/ }), "desktop");
    await waitFor(() => expect(docOf(h.text()).get(["shortcuts", 0, "location"])).toBe("desktop"));
  });
});

describe("Start screen and wizard", () => {
  it("creates a real project in four steps", async () => {
    const h = await renderStudio({ text: "" });
    await userEvent.click(screen.getByRole("button", { name: /Use the template Desktop app/ }));
    const folder = screen.getByRole("textbox", { name: /Folder with the built app/ });
    await userEvent.clear(folder);
    await userEvent.type(folder, "out/AcmeTool/publish");
    await userEvent.click(screen.getByRole("button", { name: "Next" }));
    expect(screen.getByRole("textbox", { name: /Product name/ })).toHaveValue("Acme Tool");
    await userEvent.type(screen.getByRole("textbox", { name: /Manufacturer/ }), "Acme Ltd");
    await userEvent.click(screen.getByRole("button", { name: "Next" }));
    await userEvent.click(screen.getByRole("button", { name: "Next" }));
    await userEvent.click(screen.getByRole("button", { name: "Create project" }));
    await waitFor(() => expect(docOf(h.text()).get(["product", "name"])).toBe("Acme Tool"));
    const js = docOf(h.text()).toJS() as { files: Array<{ source: string }>; shortcuts: unknown[]; scope: string };
    expect(js.files[0]!.source).toBe("out/AcmeTool/publish/");
    expect(js.shortcuts).toHaveLength(1);
    expect(js.scope).toBe("perMachine");
    expect(h.store.getState().problems.filter((p) => p.severity === "error")).toEqual([]);
    expect(h.store.getState().screen).toBe("product");
  });

  it("with an existing project the templates are disabled", async () => {
    const h = await renderStudio();
    await act(async () => h.store.navigate("start"));
    expect(screen.getAllByRole("button", { name: /Use the template/ })[0]).toBeDisabled();
  });
});

describe("edits queue", () => {
  it("rapid edits are all applied, each against the newest text", async () => {
    const h = await renderStudio();
    await act(async () => {
      h.store.setField(["product", "name"], "One");
      h.store.setField(["product", "manufacturer"], "Two");
      h.store.setField(["product", "description"], "Three");
    });
    await waitFor(() => expect(docOf(h.text()).get(["product", "description"])).toBe("Three"));
    const js = docOf(h.text()).toJS() as { product: Record<string, string> };
    expect(js.product.name).toBe("One");
    expect(js.product.manufacturer).toBe("Two");
  });
  it("a syntax error blocks edits with a message", async () => {
    const h = await renderStudio({ text: "product: [oops\n  name: x\n" });
    await act(async () => h.store.setField(["product", "name"], "y"));
    expect(h.store.getState().notice?.kind).toBe("error");
    expect(h.store.getState().problems.some((p) => p.source === "yaml")).toBe(true);
  });
});
