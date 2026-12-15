import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { PROJECT, renderWithStub } from "./rpcStub";

const docOf = (text: string) => new YamlDoc(text);
const scan = (folder: string) => ({
  exists: folder === "bin/Release/net10.0/publish/",
  fileCount: 12,
  totalBytes: 1000,
  executables: [{ path: "Acme.exe", productName: "Acme", hasIcon: true }],
  icons: [],
});

describe("Files screen (simplified)", () => {
  it("adding a picked folder creates a rule with no target subfolder", async () => {
    const h = await renderWithStub(PROJECT("files: []\n"), {}, ["bin\\Release\\publish"]);
    await act(async () => h.store.navigate("files"));
    await userEvent.click(screen.getByRole("button", { name: /Choose build folder/ }));
    await waitFor(() => expect(docOf(h.text()).get(["files", 0])).toEqual({ source: "bin/Release/publish/" }));
    expect(docOf(h.text()).has(["files", 0, "target"])).toBe(false);
    // The source path is described as "everything in ... directly in the install folder", not shown as a folder in the target.
    expect(screen.getAllByText(/directly in the install folder/).length).toBeGreaterThan(0);
  });

  it("a subfolder is only created through the explicit action", async () => {
    const h = await renderWithStub(PROJECT("files:\n  - publish/\n"));
    await act(async () => h.store.navigate("files"));
    await userEvent.click(screen.getByRole("button", { name: "Put some files in a subfolder" }));
    await userEvent.type(screen.getByRole("textbox", { name: "Folder or file to put in the subfolder" }), "config/");
    await userEvent.type(screen.getByRole("textbox", { name: "Name of the subfolder" }), "./config");
    await userEvent.click(screen.getByRole("button", { name: "Add to the subfolder" }));
    await waitFor(() => expect(docOf(h.text()).get(["files", 1])).toEqual({ source: "config/", target: "config" }));
  });

  it("auto-detect finds the publish folder through installo/scanFolder", async () => {
    const h = await renderWithStub(PROJECT(""), { "installo/scanFolder": (p) => scan(String(p.folder)) });
    await act(async () => h.store.navigate("files"));
    await userEvent.click(screen.getByRole("button", { name: "Auto-detect" }));
    await waitFor(() => expect(docOf(h.text()).get(["files", 0])).toEqual({ source: "bin/Release/net10.0/publish/" }));
    expect(h.host.calls.some((c) => c.method === "installo/scanFolder")).toBe(true);
  });

  it("shows the result tree from installo/resolveFiles: total, expandable folders, main program", async () => {
    const files = [{ path: "Acme.exe", size: 2048 }, { path: "a.dll", size: 7 }, { path: "res/b.json", size: 100 }];
    const h = await renderWithStub(PROJECT("product:\n  name: Acme\n  manufacturer: M\n  version: 1.0.0\nfiles:\n  - publish/\n"), { "installo/resolveFiles": () => ({ files, total: 3 }) });
    await act(async () => h.store.navigate("files"));
    expect(await screen.findByText("Acme.exe")).toBeInTheDocument();
    expect(screen.getByText("3 files, 2.1 KB")).toBeInTheDocument();
    expect(screen.getByText("Main program")).toBeInTheDocument();
    // A folder is collapsed until it is opened.
    expect(screen.queryByText("b.json")).toBeNull();
    await userEvent.click(screen.getByRole("button", { name: /res/ }));
    expect(screen.getByText("b.json")).toBeInTheDocument();
  });

  it("changing a rule refreshes the tree", async () => {
    const h = await renderWithStub(PROJECT("files:\n  - publish/\n"), { "installo/resolveFiles": (p) => ({ files: [{ path: (p.exclude as string[]).length ? "kept.dll" : "all.dll", size: 1 }], total: 1 }) });
    await act(async () => h.store.navigate("files"));
    expect(await screen.findByText("all.dll")).toBeInTheDocument();
    await userEvent.type(screen.getByRole("textbox", { name: "Add exclusion" }), "*.pdb{Enter}");
    expect(await screen.findByText("kept.dll")).toBeInTheDocument();
    expect(docOf(h.text()).get(["files", 0, "exclude"])).toEqual(["*.pdb"]);
  });

  it("an empty project teaches what to do and offers the primary action", async () => {
    const h = await renderWithStub(PROJECT("files: []\n"));
    await act(async () => h.store.navigate("files"));
    expect(screen.getByText(/Choose your build folder and the files that will be installed appear here/)).toBeInTheDocument();
    expect(screen.getAllByRole("button", { name: /Choose build folder/ })).toHaveLength(1);
  });

  it("a rule belongs to a defined optional part, chosen from a dropdown", async () => {
    const h = await renderWithStub(PROJECT("files:\n  - source: docs/\nfeatures:\n  - id: Main\n  - id: Docs\n    title: Documentation\n"), { "installo/resolveFiles": () => ({ files: [], total: 0 }) });
    await act(async () => h.store.navigate("files"));
    const select = screen.getByRole("combobox", { name: "Optional part" });
    expect(within(select).getAllByRole("option").map((o) => o.textContent)).toEqual(["Main (main)", "Documentation"]);
    await userEvent.selectOptions(select, "Docs");
    await waitFor(() => expect(docOf(h.text()).get(["files", 0, "feature"])).toBe("Docs"));
  });

  it("without a server it hides auto-detect and says why, without crashing", async () => {
    const h = await renderWithStub(PROJECT(""));
    await act(async () => h.store.navigate("files"));
    await userEvent.click(screen.getByRole("button", { name: "Auto-detect" }));
    expect(await screen.findByText(/needs the Installo language server/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Auto-detect" })).toBeNull();
    expect(screen.getByRole("button", { name: /Choose build folder/ })).toBeInTheDocument();
  });
});

describe("Files: exclusion picker and leave out", () => {
  const YAML = PROJECT("files:\n  - publish/\n");
  const found = [{ path: "App.exe", size: 10 }, { path: "App.pdb", size: 5 }, { path: "Lib.pdb", size: 5 }, { path: "Lib.dll", size: 7 }, { path: "docs/a.xml", size: 1 }, { path: "docs/b.xml", size: 1 }, { path: "locales/he/x.json", size: 1 }];
  // The server answers with and without the exclusions, like the real one.
  const handlers = {
    "installo/resolveFiles": (p: Record<string, unknown>) => {
      const ex = (p.exclude as string[] | undefined) ?? [];
      const files = found.filter((f) => !ex.some((g) => (g.includes("*") ? f.path.endsWith(g.replace("*", "")) : f.path === g)));
      return { files, total: files.length };
    },
  };

  it("offers the files the rule finds, quick patterns, and writes the choice", async () => {
    const h = await renderWithStub(YAML, handlers);
    await act(async () => h.store.navigate("files"));
    await userEvent.click(screen.getByRole("button", { name: "Choose from the files" }));
    const panel = await screen.findByRole("group", { name: "Files found by this rule" });
    expect(await within(panel).findByRole("checkbox", { name: "Leave out Lib.dll" })).not.toBeChecked();
    // Quick pattern for the debug files.
    await userEvent.click(within(panel).getByRole("button", { name: "Leave out *.pdb: 2 files" }));
    await waitFor(() => expect(docOf(h.text()).get(["files", 0])).toEqual({ source: "publish/", exclude: ["*.pdb"] }));
    // The files matched by the pattern show as left out and cannot be unchecked one by one.
    await waitFor(() => expect(within(panel).getByRole("checkbox", { name: "Leave out App.pdb" })).toBeDisabled());
    expect(within(panel).getByRole("checkbox", { name: "Leave out App.pdb" })).toBeChecked();
    // A single file.
    await userEvent.click(within(panel).getByRole("checkbox", { name: "Leave out Lib.dll" }));
    await waitFor(() => expect(docOf(h.text()).get(["files", 0, "exclude"])).toEqual(["*.pdb", "Lib.dll"]));
    await userEvent.click(within(panel).getByRole("checkbox", { name: "Leave out Lib.dll" }));
    await waitFor(() => expect(docOf(h.text()).get(["files", 0, "exclude"])).toEqual(["*.pdb"]));
  });

  it("searches the file list", async () => {
    const h = await renderWithStub(YAML, handlers);
    await act(async () => h.store.navigate("files"));
    await userEvent.click(screen.getByRole("button", { name: "Choose from the files" }));
    const panel = await screen.findByRole("group", { name: "Files found by this rule" });
    await within(panel).findByRole("checkbox", { name: "Leave out Lib.dll" });
    await userEvent.type(within(panel).getByRole("textbox", { name: "Search the files" }), "docs");
    expect(within(panel).getAllByRole("checkbox").map((c) => c.getAttribute("aria-label"))).toEqual(["Leave out docs/a.xml", "Leave out docs/b.xml"]);
  });

  it("the result tree has a Leave out action on files of a folder rule", async () => {
    const h = await renderWithStub(YAML, handlers);
    await act(async () => h.store.navigate("files"));
    await userEvent.click(await screen.findByRole("button", { name: "Leave out Lib.dll" }));
    await waitFor(() => expect(docOf(h.text()).get(["files", 0])).toEqual({ source: "publish/", exclude: ["Lib.dll"] }));
    await waitFor(() => expect(screen.queryByRole("button", { name: "Leave out Lib.dll" })).toBeNull());
  });

  it("says so when there is no server", async () => {
    const h = await renderWithStub(YAML);
    await act(async () => h.store.navigate("files"));
    await userEvent.click(screen.getByRole("button", { name: "Choose from the files" }));
    expect(await within(screen.getByRole("group", { name: "Files found by this rule" })).findByText(/needs the Installo server/)).toBeInTheDocument();
  });
});
