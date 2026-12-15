import { act, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { PROJECT, renderWithStub } from "./rpcStub";

const docOf = (text: string) => new YamlDoc(text);
const SCAN = { exists: true, fileCount: 3, totalBytes: 10, executables: [{ path: "Acme.exe", productName: "Acme Studio", hasIcon: true }], icons: [] };

describe("Shortcuts screen (auto)", () => {
  it("suggests the first executable and creates desktop and Start menu shortcuts", async () => {
    const h = await renderWithStub(PROJECT("files:\n  - source: bin/publish/\n    target: app\n"), { "installo/scanFolder": () => SCAN });
    await act(async () => h.store.navigate("shortcuts"));
    expect(await screen.findByText(/Found Acme.exe/)).toBeInTheDocument();
    expect(screen.getByRole("checkbox", { name: "On the desktop" })).toBeChecked();
    expect(screen.getByRole("checkbox", { name: "In the Start menu" })).toBeChecked();
    await userEvent.click(screen.getByRole("button", { name: "Create the shortcut" }));
    await waitFor(() => expect(docOf(h.text()).get(["shortcuts"])).toHaveLength(2));
    const list = docOf(h.text()).get(["shortcuts"]) as Array<Record<string, string>>;
    expect(list.map((x) => x.location).sort()).toEqual(["desktop", "startMenu"]);
    for (const x of list) expect(x).toMatchObject({ name: "Acme Studio", target: "app/Acme.exe", icon: "bin/publish/Acme.exe" });
  });

  it("shows the shortcut's real icon in the preview tiles", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\nshortcuts:\n  - name: T\n    target: T.exe\n    location: desktop\n    icon: res/app.ico,0\n"), {
      "installo/readImage": (p) => (p.path === "res/app.ico" ? { mimeType: "image/x-icon", data: "AAABAA==" } : null),
    });
    await act(async () => h.store.navigate("shortcuts"));
    await waitFor(() => expect(document.querySelector('img[src="data:image/x-icon;base64,AAABAA=="]')).not.toBeNull());
  });

  it("unchecking a place removes only that shortcut entry", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\nshortcuts:\n  - name: T\n    target: T.exe\n    location: desktop\n  - name: T\n    target: T.exe\n    location: startMenu\n"));
    await act(async () => h.store.navigate("shortcuts"));
    expect(screen.getAllByRole("group", { name: "T" })).toHaveLength(1);
    await userEvent.click(screen.getByRole("checkbox", { name: "On the desktop" }));
    await waitFor(() => expect(docOf(h.text()).get(["shortcuts"])).toEqual([{ name: "T", target: "T.exe", location: "startMenu" }]));
  });

  it("without a server it explains that detection is unavailable and still allows a manual shortcut", async () => {
    const h = await renderWithStub(PROJECT("files:\n  - publish/\n"));
    await act(async () => h.store.navigate("shortcuts"));
    expect(await screen.findByText(/needs the Installo language server/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Detect automatically" })).toBeNull();
    await userEvent.click(screen.getByRole("button", { name: "Create a shortcut to the main file" }));
    await waitFor(() => expect(docOf(h.text()).get(["shortcuts"])).toHaveLength(2));
  });
});
