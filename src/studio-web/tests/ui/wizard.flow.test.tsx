import { act, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { App } from "../../src/App";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { HostClient } from "../../src/host/client";
import { DevHost } from "../../src/host/devHost";
import { StudioStore } from "../../src/state/store";

async function open(opts: { fakeProject?: boolean; locale?: "en" | "he"; startProject?: string } = {}) {
  const host = new DevHost({ text: "", locale: opts.locale ?? "en", fakeProject: opts.fakeProject, startProject: opts.startProject });
  const client = new HostClient(host);
  const store = new StudioStore(client);
  let current = "";
  client.onMessage((m) => {
    if (m.type === "init" || m.type === "textChanged") current = m.text;
  });
  render(<App store={store} />);
  await act(async () => store.start());
  await waitFor(() => expect(store.getState().ready).toBe(true));
  return { store, text: () => current };
}
const js = (text: string) => new YamlDoc(text).toJS() as Record<string, any>;
const click = (name: string | RegExp) => userEvent.click(screen.getByRole("button", { name }));

describe("onboarding wizard", () => {
  it("no dead 'soon' button on the start screen, and the import card comes first", async () => {
    await open();
    expect(screen.queryByText(/Coming later/)).toBeNull();
    expect(screen.getByRole("button", { name: "Choose a project file..." })).toBeInTheDocument();
  });

  it("a host startProject opens the wizard on that solution right away", async () => {
    await open({ startProject: "App.sln" });
    expect(await screen.findByText(/Details were filled in for you/)).toBeInTheDocument();
    expect(screen.getByRole("textbox", { name: /Project or solution file/ })).toHaveValue("App.sln");
  });

  it("project import prefills every step and writes the project", async () => {
    const h = await open();
    await click("Choose a project file...");
    expect(await screen.findByText(/Details were filled in for you/)).toBeInTheDocument();
    // The solution has one app project and a library: no project chooser.
    expect(screen.queryByText("Which project is the installed app?")).toBeNull();
    await click("Next");
    expect(screen.getByRole("textbox", { name: /Product name/ })).toHaveValue("Acme Notes");
    expect(screen.getByRole("textbox", { name: /Manufacturer/ })).toHaveValue("Acme");
    expect(screen.getByRole("textbox", { name: /Version/ })).toHaveValue("1.2.0");
    await click("Next");
    expect(await screen.findByText(/10 files found/)).toBeInTheDocument();
    await click("Next");
    expect(screen.getByRole("combobox", { name: /Main program/ })).toHaveValue("AcmeNotes.exe");
    expect(screen.getByRole("checkbox", { name: "On the desktop" })).toBeChecked();
    expect(screen.getByRole("checkbox", { name: "In the Start menu" })).toBeChecked();
    await click("Next");
    await click("Next");
    expect(screen.getByText(/Acme Notes 1.2.0 by Acme/)).toBeInTheDocument();
    await click("Create project");
    await waitFor(() => expect(js(h.text()).product?.name).toBe("Acme Notes"));
    const doc = js(h.text());
    expect(doc.files).toEqual([{ source: "publish/", exclude: ["*.pdb"] }]);
    expect(doc.shortcuts.map((s: { location: string }) => s.location)).toEqual(["desktop", "startMenu"]);
    expect(h.store.getState().problems.filter((p) => p.severity === "error")).toEqual([]);
    expect(h.store.getState().screen).toBe("product");
  });

  it("steps expose aria-current and Skip keeps the defaults", async () => {
    const h = await open();
    await click("Choose a project file...");
    await screen.findByText(/Details were filled in for you/);
    expect(screen.getByText(/1\. Source/)).toHaveAttribute("aria-current", "step");
    await click("Skip");
    expect(screen.getByText(/2\. Product/)).toHaveAttribute("aria-current", "step");
    await userEvent.clear(screen.getByRole("textbox", { name: /Product name/ }));
    expect(screen.getByRole("button", { name: "Next" })).toBeDisabled();
    await click("Skip");
    await click("Skip");
    await click("Skip");
    await click("Skip");
    await click("Create project");
    // The emptied name falls back to a default, so the project is still valid.
    await waitFor(() => expect(js(h.text()).product?.name).toBe("My App"));
  });

  it("Skip the wizard creates the project with the defaults at once", async () => {
    const h = await open();
    await click(/Use the template Desktop app/);
    await click("Skip the wizard and use the defaults");
    await waitFor(() => expect(js(h.text()).product?.name).toBe("My App"));
    const doc = js(h.text());
    expect(doc.files[0]).not.toHaveProperty("target");
    expect(doc.shortcuts).toHaveLength(2);
    expect(h.store.getState().problems.filter((p) => p.severity === "error")).toEqual([]);
  });

  it("warns about a folder that does not exist and shows the publish command", async () => {
    await open();
    await click(/Use the template Desktop app/);
    await click("Skip");
    await click("Skip");
    const folder = screen.getByRole("textbox", { name: /Folder with the built app/ });
    await userEvent.clear(folder);
    await userEvent.type(folder, "out/missing");
    expect(await screen.findByText(/does not exist yet/)).toBeInTheDocument();
    expect(screen.getByText("dotnet publish -c Release")).toBeInTheDocument();
  });

  it("without a language server the wizard still works by hand", async () => {
    const h = await open({ fakeProject: false });
    await click(/Use the template Desktop app/);
    await userEvent.type(screen.getByRole("textbox", { name: /Build output folder/ }), "x");
    await click("Next");
    await userEvent.clear(screen.getByRole("textbox", { name: /Product name/ }));
    await userEvent.type(screen.getByRole("textbox", { name: /Product name/ }), "Hand Made");
    await userEvent.type(screen.getByRole("textbox", { name: /Manufacturer/ }), "Me");
    await click("Next");
    expect(await screen.findByText(/could not be counted here/)).toBeInTheDocument();
    await click("Next");
    await userEvent.type(screen.getByRole("combobox", { name: /Main program/ }), "Hand.exe");
    await click("Next");
    await click("Next");
    await click("Create project");
    await waitFor(() => expect(js(h.text()).product?.name).toBe("Hand Made"));
    expect(js(h.text()).shortcuts[0].target).toBe("Hand.exe");
  });

  it("shows the unavailable message when a project file is read without a server", async () => {
    await open({ fakeProject: false });
    await click("Choose a project file...");
    expect(await screen.findByText(/Reading projects is not available/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Next" })).toBeEnabled();
  });

  it("works in Hebrew", async () => {
    await open({ locale: "he" });
    expect(screen.getByRole("button", { name: "בחרו קובץ פרויקט..." })).toBeInTheDocument();
  });
});
