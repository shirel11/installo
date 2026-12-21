import { act, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { PROJECT, renderWithStub } from "./rpcStub";

const docOf = (text: string) => new YamlDoc(text);

describe("Product page", () => {
  it("offers friendly scope choices", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await act(async () => h.store.navigate("product"));
    expect(screen.getByRole("radio", { name: "For all users (needs administrator)" })).toBeChecked();
    await userEvent.click(screen.getByRole("radio", { name: "Only for the current user" }));
    await waitFor(() => expect(docOf(h.text()).get(["scope"])).toBe("perUser"));
    await userEvent.click(screen.getByRole("radio", { name: "Let the user choose" }));
    await waitFor(() => expect(docOf(h.text()).get(["scope"])).toBe("dual"));
  });

  it("takes the version from the program with a switch", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await act(async () => h.store.navigate("product"));
    await userEvent.click(screen.getByRole("switch", { name: "Take the version from the main program" }));
    await waitFor(() => expect(docOf(h.text()).get(["product", "version"])).toBe("from-assembly"));
    expect(screen.getByDisplayValue("From the program")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("switch", { name: "Take the version from the main program" }));
    await waitFor(() => expect(docOf(h.text()).get(["product", "version"])).toBe("1.0.0"));
  });

  it("creates the upgrade code by itself when it is missing and never asks for it", async () => {
    const h = await renderWithStub("product:\n  name: A\n  manufacturer: B\n  version: 1.0.0\nfiles: [a/]\n");
    await act(async () => h.store.navigate("product"));
    await waitFor(() => expect(String(docOf(h.text()).get(["product", "upgradeCode"]))).toMatch(/^[0-9A-F]{8}-([0-9A-F]{4}-){3}[0-9A-F]{12}$/i));
    expect(screen.queryByRole("textbox", { name: /Upgrade code/ })).toBeNull();
  });

  it("previews the product icon through installo/readImage", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n").replace("version: 1.0.0\n", "version: 1.0.0\n  icon: res/app.ico\n"), { "installo/readImage": () => ({ mimeType: "image/png", data: "AAAA" }) });
    await act(async () => h.store.navigate("product"));
    await waitFor(() => expect(document.querySelector('img[src="data:image/png;base64,AAAA"]')).not.toBeNull());
  });

  it("shows the version detected in the program, and clear messages when there is none or no file", async () => {
    const calls: string[] = [];
    let answer: unknown = { exists: true, version: "3.1.4.0", source: "ProductVersion", file: "C:\\x\\bin\\App.exe" };
    const h = await renderWithStub(
      PROJECT("files:\n  - bin/App.exe\n").replace("version: 1.0.0", "version: from-assembly"),
      { "installo/detectVersion": (p) => (calls.push(String(p.path)), answer) },
    );
    await act(async () => h.store.navigate("product"));
    expect(await screen.findByText("3.1.4.0")).toBeInTheDocument();
    expect(screen.getByText(/product version/)).toBeInTheDocument();
    expect(calls[0]).toBe("bin/App.exe");
    answer = { exists: true, version: null, source: null, file: "x" };
    await userEvent.click(screen.getByRole("button", { name: "Read the version again" }));
    expect(await screen.findByText(/has no version information/)).toBeInTheDocument();
    answer = { exists: false, version: null, source: null, file: null };
    await act(async () => h.store.navigate("overview"));
    await act(async () => h.store.navigate("product"));
    expect(await screen.findByText(/does not exist yet/)).toBeInTheDocument();
  });
});
