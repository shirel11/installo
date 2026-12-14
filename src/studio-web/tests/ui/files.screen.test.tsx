import { act, screen, waitFor } from "@testing-library/react";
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
    await userEvent.click(screen.getByRole("button", { name: /Choose build output folder/ }));
    await waitFor(() => expect(docOf(h.text()).get(["files", 0])).toEqual({ source: "bin/Release/publish/" }));
    expect(docOf(h.text()).has(["files", 0, "target"])).toBe(false);
    // The source path is described as "everything in ... directly in the install folder", not shown as a folder in the target.
    expect(screen.getByText(/directly in the install folder/)).toBeInTheDocument();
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

  it("shows the live preview from installo/resolveFiles", async () => {
    const h = await renderWithStub(PROJECT("files:\n  - publish/\n"), { "installo/resolveFiles": () => ({ files: [{ path: "Acme.exe", size: 5 }, { path: "a.dll", size: 7 }], total: 2 }) });
    await act(async () => h.store.navigate("files"));
    expect(await screen.findByText("Acme.exe")).toBeInTheDocument();
    expect(screen.getByText("2 files")).toBeInTheDocument();
  });

  it("without a server it hides auto-detect and says why, without crashing", async () => {
    const h = await renderWithStub(PROJECT(""));
    await act(async () => h.store.navigate("files"));
    await userEvent.click(screen.getByRole("button", { name: "Auto-detect" }));
    expect(await screen.findByText(/needs the Installo language server/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Auto-detect" })).toBeNull();
    expect(screen.getByRole("button", { name: /Choose build output folder/ })).toBeInTheDocument();
  });
});
