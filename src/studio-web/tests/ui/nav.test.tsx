import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { ALL_PAGES, NAV, pageOfPath, resolvePage } from "../../src/doc/nav";
import { TOPIC_OF_KEY } from "../../src/doc/model";
import { PROJECT, renderWithStub } from "./rpcStub";
import { renderStudio } from "./helpers";

const nav = () => screen.getByRole("navigation", { name: "Project sections" });

describe("navigation by task", () => {
  it("has the eight task groups in order", () => {
    expect(NAV.map((g) => g.id)).toEqual(["overview", "product", "values", "install", "prerequisites", "experience", "system", "distribute"]);
  });

  it("every top-level key has a page, and every page resolves back to a screen of its topic", () => {
    for (const key of Object.keys(TOPIC_OF_KEY)) {
      const page = ALL_PAGES.find((p) => p.id === pageOfPath([key]))!;
      expect(page, key).toBeDefined();
      expect(page.topic, key).toBe(TOPIC_OF_KEY[key]);
    }
    expect(resolvePage("services", ["firewall", 0])).toBe("firewall");
    expect(resolvePage("shortcuts", ["protocols", 0])).toBe("filetypes");
  });

  it("shows groups, opens sub-pages under the selected group and keeps advanced pages out until Advanced is on", async () => {
    const h = await renderStudio({ text: PROJECT("files: [a/]\n"), landing: true });
    const n = within(nav());
    for (const name of ["Overview", "Product", "What gets installed", "Required software", "Installer screens", "System changes", "Build and distribute"]) {
      expect(n.getByRole("button", { name: new RegExp(name) })).toBeInTheDocument();
    }
    expect(h.store.getState().page).toBe("overview");
    expect(n.queryByRole("button", { name: "Files" })).not.toBeInTheDocument();
    await userEvent.click(n.getByRole("button", { name: /What gets installed/ }));
    expect(h.store.getState().page).toBe("files");
    expect(n.getByRole("button", { name: "Files" })).toHaveAttribute("aria-current", "page");
    expect(n.getByRole("button", { name: "File types and protocols" })).toBeInTheDocument();
    await userEvent.click(n.getByRole("button", { name: "File types and protocols" }));
    expect(h.store.getState().screen).toBe("shortcuts");
    expect(screen.getByRole("heading", { level: 2, name: "File types and protocols" })).toBeInTheDocument();

    await userEvent.click(n.getByRole("button", { name: /System changes/ }));
    expect(n.getByRole("button", { name: "Firewall and network" })).toBeInTheDocument();
    expect(n.queryByRole("button", { name: "IIS" })).not.toBeInTheDocument();
    await userEvent.click(n.getByRole("switch", { name: "Show advanced" }));
    expect(n.getByRole("button", { name: "IIS" })).toBeInTheDocument();
  });

  it("a sub-page shows only its own section", async () => {
    const h = await renderStudio({ text: PROJECT("services:\n  - name: Svc\n    executable: svc.exe\nfirewall:\n  - name: Rule\n    port: 80\n") });
    await act(async () => h.store.navigatePage("firewall"));
    expect(screen.getByRole("heading", { level: 2, name: "Firewall and network" })).toBeInTheDocument();
    expect(screen.getByRole("group", { name: "Rule" })).toBeInTheDocument();
    expect(screen.queryByRole("group", { name: "Svc" })).not.toBeInTheDocument();
    await act(async () => h.store.navigatePage("services"));
    expect(screen.getByRole("group", { name: "Svc" })).toBeInTheDocument();
    expect(screen.queryByRole("group", { name: "Rule" })).not.toBeInTheDocument();
  });

  it("rolls problem counts up to the group and goes to the field of a problem on a sub-page", async () => {
    const h = await renderStudio({ text: PROJECT("firewall:\n  - name: Rule\n    protocol: nope\n") });
    const n = within(nav());
    const group = n.getByRole("button", { name: /System changes/ });
    expect(group).toHaveAccessibleName(/System changes, \d+ problems?/);
    await act(async () => h.store.navigate("services", ["firewall", 0, "protocol"]));
    expect(h.store.getState().page).toBe("firewall");
    await waitFor(() => expect(document.activeElement?.closest("[data-path]")?.getAttribute("data-path")).toBe("firewall.0.protocol"));
    expect(n.getByRole("button", { name: /Firewall and network/ })).toHaveAttribute("aria-current", "page");
  });

  it("keeps the Start screen reachable when there is no project", async () => {
    await renderStudio({ text: "" });
    expect(within(nav()).getByRole("button", { name: "Start" })).toHaveAttribute("aria-current", "page");
  });

  it("Required software teaches what belongs on the page", async () => {
    const h = await renderStudio({ text: PROJECT("") });
    await act(async () => h.store.navigatePage("prerequisites"));
    expect(screen.getAllByText(/Nothing is required yet/).length).toBeGreaterThan(0);
  });
});

describe("Build MSI", () => {
  it("is disabled with an explanation when there is no server", async () => {
    await renderStudio({ text: PROJECT("") });
    const b = screen.getByRole("button", { name: "Build MSI" });
    expect(b).toHaveAttribute("aria-disabled", "true");
    expect(screen.getByRole("button", { name: "Test UI" })).toBeEnabled();
  });

  it("calls installo/build with the document and shows the output path", async () => {
    const h = await renderWithStub(PROJECT(""), {
      "installo/version": () => ({ version: "1" }),
      "installo/build": () => ({ success: true, msiPath: "C:\\out\\Acme.msi", diagnostics: [] }),
    });
    await waitFor(() => expect(h.store.getState().languageServer).toBe(true));
    await waitFor(() => expect(h.store.getState().problems.some((p) => p.severity === "error")).toBe(true)); // the project has no files
    await userEvent.click(screen.getByRole("button", { name: "Build MSI" }));
    // This small project still has a problem (no files), so the build asks first.
    await userEvent.click(await screen.findByRole("button", { name: "Build anyway", hidden: true }));
    await waitFor(() => expect(screen.getAllByText("C:\\out\\Acme.msi").length).toBeGreaterThan(0));
    const call = h.host.calls.find((c) => c.method === "installo/build")!;
    expect(call.params.uri).toBe(h.store.getState().uri);
    expect(h.store.getState().build.status).toBe("done");
  });

  it("shows the number of problems and opens the Problems panel when the build fails", async () => {
    const h = await renderWithStub(PROJECT(""), {
      "installo/version": () => ({ version: "1" }),
      "installo/build": () => ({ success: false, diagnostics: [{}, {}] }),
    });
    await waitFor(() => expect(h.store.getState().languageServer).toBe(true));
    await waitFor(() => expect(h.store.getState().problems.some((p) => p.severity === "error")).toBe(true)); // the project has no files
    await act(async () => h.store.setProblemsOpen(false));
    await userEvent.click(screen.getByRole("button", { name: "Build MSI" }));
    await userEvent.click(await screen.findByRole("button", { name: "Build anyway", hidden: true }));
    await waitFor(() => expect(screen.getByText("The build failed with 2 problems.")).toBeInTheDocument());
    expect(h.store.getState().problemsOpen).toBe(true);
  });

  it("asks before building a project with problems, and Fix them focuses the Problems panel", async () => {
    const h = await renderWithStub(PROJECT(""), {
      "installo/version": () => ({ version: "1" }),
      "installo/build": () => ({ success: true, msiPath: "C:\\out\\Acme.msi", diagnostics: [] }),
    });
    await waitFor(() => expect(h.store.getState().languageServer).toBe(true));
    await waitFor(() => expect(h.store.getState().problems.some((p) => p.severity === "error")).toBe(true)); // the project has no files
    await act(async () => h.store.setProblemsOpen(false));
    await userEvent.click(screen.getByRole("button", { name: "Build MSI" }));
    expect(await screen.findByRole("dialog", { hidden: true })).toHaveTextContent(/There (is|are) \d+ problems?/);
    expect(h.host.calls.some((c) => c.method === "installo/build")).toBe(false);
    await userEvent.click(screen.getByRole("button", { name: "Fix them", hidden: true }));
    await waitFor(() => expect(h.store.getState().problemsOpen).toBe(true));
    expect(h.host.calls.some((c) => c.method === "installo/build")).toBe(false);
  });

  it("is in the command palette together with Validate", async () => {
    const h = await renderStudio({ text: PROJECT("") });
    await act(async () => h.store.setPalette(true));
    const box = await screen.findByRole("combobox", { name: "Type a command or search the project", hidden: true }, { timeout: 10000 });
    await userEvent.type(box, "Build MSI");
    expect(screen.getByRole("option", { name: "Build MSI", hidden: true })).toBeInTheDocument();
    await userEvent.clear(box);
    await userEvent.type(box, "Validate");
    expect(screen.getByRole("option", { name: "Validate the project", hidden: true })).toBeInTheDocument();
  });
});

describe("Overview", () => {
  it("lists what is configured and what is left, each row linking to its page", async () => {
    const h = await renderStudio({ text: PROJECT("files: [a/]\n"), landing: true });
    expect(screen.getByRole("heading", { level: 2, name: "Overview" })).toBeInTheDocument();
    const list = screen.getByRole("list", { name: "Checklist" });
    expect(within(list).getAllByRole("listitem")).toHaveLength(7);
    expect(within(list).getByText("1 file rule.")).toBeInTheDocument();
    expect(within(list).getByText(/No shortcuts yet/)).toBeInTheDocument();
    await userEvent.click(within(list).getByRole("button", { name: "Open Shortcuts" }));
    expect(h.store.getState().page).toBe("shortcuts");
  });

  it("marks an incomplete product and reports problems", async () => {
    await renderStudio({ text: "product:\n  name: X\nfiles: []\n", landing: true });
    const list = screen.getByRole("list", { name: "Checklist" });
    expect(within(list).getByText("Add the name, manufacturer and version.")).toBeInTheDocument();
    expect(screen.getByText(/problems to fix before you build/)).toBeInTheDocument();
  });
});
