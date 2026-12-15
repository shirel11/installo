import { act, fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { ALL_PAGES } from "../../src/doc/nav";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { makeT } from "../../src/i18n";
import { renderStudio, autoExpandMore } from "./helpers";

const docOf = (text: string) => new YamlDoc(text);

describe("shell", () => {
  it("shows navigation topics with problem badges, landmarks and the status bar", async () => {
    await renderStudio({ text: "product:\n  name: X\n  version: bad\nfiles: []\n" });
    expect(screen.getByRole("navigation", { name: "Project sections" })).toBeInTheDocument();
    expect(screen.getByRole("main")).toBeInTheDocument();
    // The field help panel is closed until the user opens it.
    expect(screen.queryByRole("complementary")).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Help" }));
    expect(screen.getByRole("complementary")).toBeInTheDocument();
    expect(screen.getByRole("banner")).toBeInTheDocument();
    expect(screen.getByRole("contentinfo")).toBeInTheDocument();
    expect(screen.getByRole("region", { name: "Problems" })).toBeInTheDocument();
    const productBtn = screen.getByRole("button", { name: /^Product/ });
    expect(productBtn).toHaveAttribute("aria-current", "page");
    expect(productBtn).toHaveAccessibleName(/Product, \d+ problems?/);
  });

  it("announces the problem count in a polite live region", async () => {
    await renderStudio({ text: "product:\n  name: X\n  version: bad\nfiles: []\n" });
    const status = screen.getAllByRole("status").find((n) => /error|problem/.test(n.textContent ?? ""))!;
    expect(status).toHaveAttribute("aria-live", "polite");
    expect(status.textContent).toMatch(/\d+ errors?/);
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
    // INS5101 is about signing: with no usable field it opens the Signing page instead of a guessed field.
    expect(p.page).toBe("signing");
  });

  it("Ctrl+K and Ctrl+Shift+P open the command palette; Enter runs the first match", async () => {
    const h = await renderStudio();
    fireEvent.keyDown(window, { key: "k", ctrlKey: true });
    const box = await screen.findByRole("combobox", { name: "Type a command or search the project", hidden: true }, { timeout: 10000 });
    await userEvent.type(box, "go to shortcuts");
    await userEvent.keyboard("{Enter}");
    await waitFor(() => expect(h.store.getState().screen).toBe("shortcuts"));
    fireEvent.keyDown(window, { key: "P", ctrlKey: true, shiftKey: true });
    expect(await screen.findByRole("combobox", { name: "Type a command or search the project", hidden: true }, { timeout: 10000 })).toBeInTheDocument();
  });

  it("the palette lists every screen and searches the project model", async () => {
    const h = await renderStudio();
    await act(async () => h.store.setPalette(true));
    const box = await screen.findByRole("combobox", { name: "Type a command or search the project", hidden: true }, { timeout: 10000 });
    // Waits for the list: under load the options can render a tick after the box.
    await waitFor(() => {
      const options = screen.getAllByRole("option", { hidden: true }).map((o) => o.textContent);
      // Every page of the navigation has a "Go to" command (the list is derived from nav.ts).
      const t = makeT("en");
      for (const p of ALL_PAGES) expect(options.some((o) => o?.includes(t("cmd.goto", { screen: t(p.title) })))).toBe(true);
    }, { timeout: 8000 });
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
    // Scoped to the field: once the edit is committed the Problems panel lists the same issue on purpose.
    const field = input.closest("[data-path]") as HTMLElement;
    expect(await within(field).findByText(/Use the form 1\.4\.0/)).toBeInTheDocument();
  });

  it("From assembly writes from-assembly", async () => {
    const h = await renderStudio();
    await userEvent.click(screen.getByRole("switch", { name: "Take the version from the main program" }));
    await waitFor(() => expect(docOf(h.text()).get(["product", "version"])).toBe("from-assembly"));
  });

  it("scope cards write scope in schema order, language uses a number", async () => {
    const h = await renderStudio({ text: "product:\n  name: A\n  manufacturer: B\n  version: 1.0.0\n  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93\nfiles:\n  - a/\n" });
    await userEvent.click(screen.getByRole("radio", { name: /Only for the current user/ }));
    await waitFor(() => expect(docOf(h.text()).get(["scope"])).toBe("perUser"));
    expect(h.text().indexOf("scope:")).toBeLessThan(h.text().indexOf("files:"));
    await userEvent.selectOptions(screen.getByRole("combobox", { name: /Installer language/ }), "1037");
    await waitFor(() => expect(docOf(h.text()).get(["product", "language"])).toBe(1037));
  });

  it("advanced section is collapsed until asked for; the upgrade code warning is there; generate asks twice", async () => {
    const h = await renderStudio();
    // The Advanced switch decides whether "More options" exists; the button opens it.
    expect(screen.queryByRole("button", { name: "More options" })).toBeNull();
    await act(async () => h.store.setAdvanced(true));
    const adv = screen.getByRole("button", { name: "More options" });
    expect(adv).toHaveAttribute("aria-expanded", "false");
    expect(screen.queryByText(/Never change the upgrade code/)).toBeNull();
    await userEvent.click(adv);
    expect(await screen.findByText(/Never change the upgrade code/)).toBeVisible();
    const old = docOf(h.text()).get(["product", "upgradeCode"]);
    // Generate asks only once the parsed project has a code (Copy turns on then); under load parsing can lag the click.
    await waitFor(() => expect(screen.getByRole("button", { name: "Copy" })).toBeEnabled());
    await userEvent.click(await screen.findByRole("button", { name: "Generate new" }));
    // Under load Fluent can leave the modal tree marked aria-hidden for a while, so look inside the open dialog with hidden: true.
    const dialog = within(await screen.findByRole("dialog", { hidden: true }, { timeout: 10000 }));
    const confirm = dialog.getByRole("button", { name: "Replace the code", hidden: true });
    expect(confirm).toBeDisabled();
    await userEvent.click(dialog.getByRole("checkbox", { hidden: true }));
    await waitFor(() => expect(confirm).toBeEnabled());
    await userEvent.click(confirm);
    await waitFor(() => expect(docOf(h.text()).get(["product", "upgradeCode"])).not.toBe(old));
    expect(String(docOf(h.text()).get(["product", "upgradeCode"]))).toMatch(/^[0-9A-F]{8}(-[0-9A-F]{4}){3}-[0-9A-F]{12}$/);
  });

  it("a missing upgrade code is generated by the Product page itself", async () => {
    const h = await renderStudio({ text: "product:\n  name: A\n  manufacturer: B\n  version: 1.0.0\nfiles:\n  - a/\n" });
    // Nobody types an upgrade code: the Product page creates it.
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
    expect(screen.getAllByText(/C:\\Program Files\\Acme\\Agent/).length).toBeGreaterThan(0);
    expect(screen.getAllByText(/publish\//).length).toBeGreaterThan(0);
  });

  it("selecting a rule lets you add and remove exclusions without touching other text", async () => {
    const h = await renderStudio();
    await act(async () => h.store.navigate("files"));
    await userEvent.type((await screen.findAllByRole("textbox", { name: "Add exclusion" }))[0]!, "*.log{Enter}");
    await waitFor(() => expect(docOf(h.text()).get(["files", 0, "exclude"])).toEqual(["*.pdb", "*.log"]));
    await userEvent.click(screen.getByRole("button", { name: "Remove the exclusion *.pdb" }));
    await waitFor(() => expect(docOf(h.text()).get(["files", 0, "exclude"])).toEqual(["*.log"]));
    // The dev host now answers installo/resolveFiles, so the live list is shown instead of the "unavailable" note.
    await waitFor(() => expect(screen.queryByText(/needs the Installo language server/)).toBeNull());
  });

  it("a shorthand rule becomes a full rule when a target is set", async () => {
    const h = await renderStudio({ text: "product:\n  name: A\n  manufacturer: B\n  version: 1.0.0\n  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93\nfiles:\n  - app/\n" });
    await act(async () => h.store.navigate("files"));
    await act(async () => h.store.setAdvanced(true));
    autoExpandMore();
    const target = await screen.findByRole("textbox", { name: /Target subfolder/ });
    await userEvent.type(target, "bin");
    fireEvent.blur(target);
    await waitFor(() => expect(docOf(h.text()).get(["files", 0])).toEqual({ source: "app/", target: "bin" }));
    await act(async () => h.store.setAdvanced(false));
  });

  it("empty state offers one action", async () => {
    const h = await renderStudio({ text: "product:\n  name: A\n  manufacturer: B\n  version: 1.0.0\n  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93\n" });
    await act(async () => h.store.navigate("files"));
    await userEvent.click(screen.getByRole("button", { name: /Choose build folder/ }));
    await waitFor(() => expect(docOf(h.text()).get(["files", 0, "source"])).toBe("publish/"));
  });
});

describe("Shortcuts screen", () => {
  it("shows cards with a preview, adds a desktop and Start menu pair and removes", async () => {
    const h = await renderStudio();
    await act(async () => h.store.navigate("shortcuts"));
    expect(screen.getByRole("img", { name: /Preview: Acme Agent Console In the Start menu/ })).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Add a shortcut" }));
    await waitFor(() => expect(docOf(h.text()).get(["shortcuts"])).toHaveLength(3));
    await userEvent.click(screen.getAllByRole("button", { name: "Remove shortcut" })[0]!);
    await waitFor(() => expect(docOf(h.text()).get(["shortcuts"])).toHaveLength(2));
  });

  it("empty state with one primary action creates the first shortcut", async () => {
    const h = await renderStudio({ text: "product:\n  name: A\n  manufacturer: B\n  version: 1.0.0\n  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93\nfiles:\n  - source: app/App.exe\n" });
    await act(async () => h.store.navigate("shortcuts"));
    await userEvent.click(screen.getByRole("button", { name: "Create a shortcut to the main file" }));
    await waitFor(() => expect(docOf(h.text()).get(["shortcuts", 0, "target"])).toBe("App.exe"));
    expect(docOf(h.text()).get(["shortcuts", 1, "location"])).toBe("startMenu");
  });

  it("the location checkboxes add and remove a shortcut entry per place", async () => {
    const h = await renderStudio();
    await act(async () => h.store.navigate("shortcuts"));
    await userEvent.click(screen.getByRole("checkbox", { name: "On the desktop" }));
    await waitFor(() => expect(docOf(h.text()).get(["shortcuts", 1, "location"])).toBe("desktop"));
  });
});

describe("Start screen and wizard", () => {
  it("creates a real project from a template through the onboarding wizard", async () => {
    const h = await renderStudio({ text: "" });
    await userEvent.click(screen.getByRole("button", { name: /Use the template Desktop app/ }));
    const folder = screen.getByRole("textbox", { name: /Build output folder/ });
    await userEvent.clear(folder);
    await userEvent.type(folder, "out/AcmeTool/publish");
    await userEvent.click(screen.getByRole("button", { name: "Next" }));
    expect(screen.getByRole("textbox", { name: /Product name/ })).toHaveValue("Acme Tool");
    await userEvent.type(screen.getByRole("textbox", { name: /Manufacturer/ }), "Acme Ltd");
    for (let i = 0; i < 4; i++) await userEvent.click(screen.getByRole("button", { name: "Next" }));
    await userEvent.click(screen.getByRole("button", { name: "Create project" }));
    await waitFor(() => expect(docOf(h.text()).get(["product", "name"])).toBe("Acme Tool"));
    const js = docOf(h.text()).toJS() as { files: Array<{ source: string }>; shortcuts: unknown[]; scope: string };
    expect(js.files[0]!.source).toBe("out/AcmeTool/publish/");
    expect(js.shortcuts).toHaveLength(2);
    expect(js.scope).toBe("perMachine");
    expect(h.store.getState().problems.filter((p) => p.severity === "error")).toEqual([]);
    expect(h.store.getState().screen).toBe("product");
  });

  it("with an existing project the new-project choices are hidden", async () => {
    const h = await renderStudio();
    await act(async () => h.store.navigate("start"));
    expect(screen.queryAllByRole("button", { name: /Use the template/ })).toHaveLength(0);
    expect(screen.getByRole("button", { name: "Continue to Product" })).toBeInTheDocument();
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
