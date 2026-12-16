import { act, fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { PROJECT, renderWithStub } from "./rpcStub";
import { autoExpandMore, stopAutoExpandMore } from "./expand";

const docOf = (text: string) => new YamlDoc(text);
const open = async (extra = "files: [a/]\n", handlers: Parameters<typeof renderWithStub>[1] = {}) => {
  const h = await renderWithStub(PROJECT(extra), handlers);
  await act(async () => h.store.navigate("prerequisites"));
  return h;
};
afterEach(() => stopAutoExpandMore());

describe("Required software page", () => {
  it("is called Required software, explains setup.exe and shows the whole catalog", async () => {
    await open();
    expect(screen.getAllByRole("heading", { level: 2, name: "Required software" })).toHaveLength(1);
    expect(screen.getByText(/also produces a setup.exe next to the MSI/)).toBeInTheDocument();
    const catalog = screen.getByRole("list", { name: "Catalog" });
    expect(within(catalog).getAllByRole("listitem")).toHaveLength(12);
    expect(within(catalog).getByText(".NET 8 Desktop Runtime")).toBeInTheDocument();
  });

  it("adds a catalog entry with one click, searches, and removes it", async () => {
    const h = await open();
    await userEvent.type(screen.getByRole("textbox", { name: "Search the catalog" }), "webview");
    const catalog = screen.getByRole("list", { name: "Catalog" });
    expect(within(catalog).getAllByRole("listitem")).toHaveLength(1);
    await userEvent.click(screen.getByRole("button", { name: "Add Microsoft Edge WebView2 Runtime" }));
    await waitFor(() => expect(docOf(h.text()).get(["prerequisites"])).toEqual(["webview2"]));
    expect(within(catalog).getByText("Added")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Remove Microsoft Edge WebView2 Runtime" }));
    await waitFor(() => expect(docOf(h.text()).has(["prerequisites"])).toBe(false));
  });

  it("marks a catalog entry optional by turning it into an object", async () => {
    const h = await open("files: [a/]\nprerequisites:\n  - dotnet-desktop-8\n");
    await userEvent.click(screen.getByRole("checkbox", { name: "The user may untick it" }));
    await waitFor(() => expect(docOf(h.text()).get(["prerequisites"])).toEqual([{ id: "dotnet-desktop-8", optional: true }]));
  });

  it("computes the sha256 of a local copy with the server and writes it", async () => {
    const calls: unknown[] = [];
    const sha = "b".repeat(64);
    const h = await open("files: [a/]\nprerequisites:\n  - name: Runtime\n    url: https://example.com/rt.exe\n", { "installo/hashFile": (p) => (calls.push(p), { sha256: sha, size: 3 }) });
    await act(async () => h.store.setAdvanced(true));
    autoExpandMore();
    const compute = await screen.findByRole("button", { name: "Compute" });
    expect(compute).toBeDisabled();
    await userEvent.type(screen.getByRole("textbox", { name: /Local copy of the file/ }), "redist/rt.exe");
    await userEvent.click(compute);
    await waitFor(() => expect(docOf(h.text()).get(["prerequisites", 0, "sha256"])).toBe(sha));
    expect(calls).toEqual([expect.objectContaining({ path: "redist/rt.exe" })]);
  });

  it("shows what was detected for the app and adds it", async () => {
    const h = await open("files: [publish/]\n", { "installo/suggest": () => ({ suggestions: [{ kind: "prerequisite", title: ".NET 8 Desktop Runtime", reason: "The app targets WindowsDesktop 8.", yaml: "prerequisites:\n  - dotnet-desktop-8\n", confidence: "high", section: "prerequisites" }, { kind: "service", title: "A service", reason: "x", yaml: "services: []", confidence: "low", section: "services" }] }) });
    const list = await screen.findByRole("list", { name: "Detected for your app" });
    expect(within(list).getAllByRole("listitem")).toHaveLength(1);
    await userEvent.click(within(list).getByRole("button", { name: "Add .NET 8 Desktop Runtime" }));
    await waitFor(() => expect(docOf(h.text()).get(["prerequisites"])).toEqual(["dotnet-desktop-8"]));
    expect(within(list).getByText("Added")).toBeInTheDocument();
  });

  it("builds a custom entry: name, download with sha256, silent arguments and a detect rule", async () => {
    const h = await open();
    await act(async () => h.store.setAdvanced(true));
    autoExpandMore();
    await userEvent.click(screen.getByRole("button", { name: "Add custom software" }));
    await waitFor(() => expect(docOf(h.text()).get(["prerequisites", 0, "name"])).toBe("New software"));
    await userEvent.selectOptions(screen.getByRole("combobox", { name: "Where it comes from" }), "url");
    await waitFor(() => expect(docOf(h.text()).get(["prerequisites", 0, "url"])).toBe(""));
    const url = screen.getByRole("textbox", { name: /Download link/ });
    await userEvent.type(url, "https://example.com/rt.exe");
    fireEvent.blur(url);
    const sha = "a".repeat(64);
    const hash = screen.getByRole("textbox", { name: /SHA-256/ });
    await userEvent.type(hash, sha);
    fireEvent.blur(hash);
    const args = screen.getByRole("textbox", { name: /Silent arguments/ });
    await userEvent.type(args, "/quiet");
    fireEvent.blur(args);
    await userEvent.click(screen.getByRole("button", { name: "Add a check" }));
    await waitFor(() => expect(docOf(h.text()).get(["prerequisites", 0, "detect"])).toEqual([{ file: { path: "" } }]));
    await userEvent.selectOptions(screen.getByRole("combobox", { name: "Kind of check" }), "registry");
    const key = await screen.findByRole("textbox", { name: /Registry key/ });
    await userEvent.type(key, "HKLM\\SOFTWARE\\Contoso");
    fireEvent.blur(key);
    await waitFor(() =>
      expect(docOf(h.text()).get(["prerequisites", 0])).toMatchObject({ name: "New software", url: "https://example.com/rt.exe", sha256: sha, arguments: "/quiet", detect: [{ registry: { key: "HKLM\\SOFTWARE\\Contoso" } }] }),
    );
    // Success and reboot codes live under More options.
    const codes = screen.getByRole("textbox", { name: /Exit codes that mean success/ });
    await userEvent.type(codes, "0, 1638");
    fireEvent.blur(codes);
    await waitFor(() => expect(docOf(h.text()).get(["prerequisites", 0, "successCodes"])).toEqual([0, 1638]));
  });

  it("shows the bundle options once something is required", async () => {
    const h = await open("files: [a/]\nprerequisites:\n  - webview2\n");
    expect(screen.queryByRole("textbox", { name: "File name" })).toBeNull();
    await userEvent.click(screen.getByRole("checkbox", { name: "Also build a setup.exe that installs the required software first" }));
    await waitFor(() => expect(docOf(h.text()).get(["bundle", "enabled"])).toBe(true));
    await userEvent.click(screen.getByRole("checkbox", { name: /works without internet/ }));
    await waitFor(() => expect(docOf(h.text()).get(["bundle", "offline"])).toBe(true));
    const name = screen.getByRole("textbox", { name: "File name" });
    await userEvent.type(name, "Setup.exe");
    fireEvent.blur(name);
    await waitFor(() => expect(docOf(h.text()).get(["bundle", "fileName"])).toBe("Setup.exe"));
  });
});

describe("System requirements", () => {
  it("sets Windows, architecture, administrator and memory, each with the message the user sees", async () => {
    const h = await open();
    await userEvent.selectOptions(screen.getByRole("combobox", { name: "Minimum Windows" }), "10");
    await waitFor(() => expect(docOf(h.text()).get(["requirements", "windows"])).toBe("10"));
    expect(screen.getByText("Acme Tool requires Windows 10 or later.")).toBeInTheDocument();
    await userEvent.selectOptions(screen.getByRole("combobox", { name: "Processor" }), "x64");
    await waitFor(() => expect(docOf(h.text()).get(["requirements", "architecture"])).toBe("x64"));
    expect(screen.getByText(/requires a 64-bit \(x64\) version of Windows/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("checkbox", { name: "Must be installed by an administrator" }));
    await waitFor(() => expect(docOf(h.text()).get(["requirements", "admin"])).toBe(true));
    await userEvent.selectOptions(screen.getByRole("combobox", { name: "Minimum memory" }), "4096");
    await waitFor(() => expect(docOf(h.text()).get(["requirements", "memoryMb"])).toBe(4096));
    expect(screen.getByText(/at least 4096 MB of memory/)).toBeInTheDocument();
  });

  it("lists software that must be installed, with the generated message", async () => {
    const h = await open();
    await userEvent.click(screen.getByRole("button", { name: "Add software" }));
    await waitFor(() => expect(docOf(h.text()).get(["requirements", "installed", 0])).toEqual({ name: "New software", registry: "" }));
    const key = screen.getByRole("textbox", { name: /Registry key or value/ });
    await userEvent.type(key, "HKLM\\Software\\Contoso@Version");
    fireEvent.blur(key);
    await waitFor(() => expect(docOf(h.text()).get(["requirements", "installed", 0, "registry"])).toBe("HKLM\\Software\\Contoso@Version"));
    expect(screen.getByText("Acme Tool requires New software. Install it, then run this installer again.")).toBeInTheDocument();
    await userEvent.selectOptions(screen.getByRole("combobox", { name: "Requirement" }), "false");
    await waitFor(() => expect(docOf(h.text()).get(["requirements", "installed", 0, "present"])).toBe(false));
    expect(screen.getByText(/cannot be installed while New software is installed/)).toBeInTheDocument();
  });
});
