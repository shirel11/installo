import { act, fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { PROJECT, renderWithStub } from "./rpcStub";
import { autoExpandMore, stopAutoExpandMore } from "./expand";

const chainOf = (text: string) => new YamlDoc(text).get(["bundle", "chain"]);
const open = async (extra: string) => {
  const h = await renderWithStub(PROJECT(extra));
  await act(async () => h.store.navigate("prerequisites"));
  return h;
};
afterEach(() => stopAutoExpandMore());

const typeAndLeave = async (box: HTMLElement, value: string) => {
  await userEvent.clear(box);
  await userEvent.type(box, value);
  fireEvent.blur(box);
};

describe("setup.exe chain (bundle.chain)", () => {
  it("asks to turn on setup.exe before the chain can be edited", async () => {
    const h = await open("files: [a/]\n");
    expect(screen.getByText(/turn on setup.exe above/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Add a package" })).toBeNull();
    await userEvent.click(screen.getByRole("checkbox", { name: /Also build a setup.exe/ }));
    await waitFor(() => expect(new YamlDoc(h.text()).get(["bundle", "enabled"])).toBe(true));
    expect(screen.getByRole("button", { name: "Add a package" })).toBeInTheDocument();
  });

  it("adds packages and the main MSI, reorders them and edits their fields", async () => {
    const h = await open("files: [a/]\nbundle:\n  enabled: true\n");
    await act(async () => h.store.setAdvanced(true));
    autoExpandMore();

    await userEvent.click(screen.getByRole("button", { name: "Add a package" }));
    await waitFor(() => expect(chainOf(h.text())).toEqual([{ name: "New package", source: "" }]));
    await typeAndLeave(screen.getByRole("textbox", { name: /^Name/ }), "Contoso Agent");
    await typeAndLeave(screen.getByRole("textbox", { name: /Package file/ }), "agent/Agent.msi");
    await waitFor(() => expect(chainOf(h.text())).toEqual([{ name: "Contoso Agent", source: "agent/Agent.msi" }]));

    // The main MSI goes last until it is placed; then it can be moved up.
    expect(screen.getByText(/Your MSI is installed last/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Add your MSI to the order" }));
    await waitFor(() => expect(chainOf(h.text())).toEqual([{ name: "Contoso Agent", source: "agent/Agent.msi" }, "product"]));
    expect(screen.queryByRole("button", { name: "Add your MSI to the order" })).toBeNull();
    const product = screen.getByRole("group", { name: "Your MSI (this project)" });
    await userEvent.click(within(product).getByRole("button", { name: /More actions for/ }));
    await userEvent.click(await screen.findByRole("menuitem", { name: /Move Your MSI \(this project\) up/ }));
    await waitFor(() => expect(chainOf(h.text())).toEqual(["product", { name: "Contoso Agent", source: "agent/Agent.msi" }]));

    // msi fields: a property, a condition, not vital, visible.
    const agent = screen.getByRole("group", { name: "Contoso Agent" });
    await userEvent.click(within(agent).getByRole("button", { name: "Add a property" }));
    await typeAndLeave(within(agent).getByRole("textbox", { name: /^Property/ }), "AGENT_MODE");
    await typeAndLeave(within(agent).getByRole("textbox", { name: /^Value/ }), "server");
    await typeAndLeave(within(agent).getByRole("textbox", { name: /Command line property/ }), "TOOLS=1");
    await userEvent.click(within(agent).getByRole("checkbox", { name: "x64" }));
    await userEvent.click(within(agent).getByRole("checkbox", { name: "Stop and roll back if it fails" }));
    await userEvent.click(within(agent).getByRole("checkbox", { name: "Keep its own entry in Apps & Features" }));
    await waitFor(() =>
      expect(chainOf(h.text())).toEqual([
        "product",
        { name: "Contoso Agent", source: "agent/Agent.msi", properties: { AGENT_MODE: "server" }, when: { property: "TOOLS=1", arch: "x64" }, vital: false, visible: true },
      ]),
    );
    // The upgrade code of the bundle appears once there is a chain.
    expect(screen.getByRole("textbox", { name: /Upgrade code of setup.exe/ })).toBeInTheDocument();
  });

  it("shows the exe fields for an exe package", async () => {
    const h = await open("files: [a/]\nbundle:\n  chain:\n    - name: Viewer\n      source: viewer/setup.exe\n");
    await act(async () => h.store.setAdvanced(true));
    autoExpandMore();
    expect(screen.queryByText(/turn on setup.exe above/)).toBeNull();
    await typeAndLeave(screen.getByRole("textbox", { name: /Install arguments/ }), "/S");
    await typeAndLeave(screen.getByRole("textbox", { name: /Uninstall arguments/ }), "/S /uninstall");
    await typeAndLeave(screen.getByRole("textbox", { name: /Repair arguments/ }), "/S /repair");
    expect(screen.getByRole("button", { name: "Add a check" })).toBeInTheDocument();
    expect(screen.queryByRole("checkbox", { name: "Keep its own entry in Apps & Features" })).toBeNull();
    await waitFor(() => expect(chainOf(h.text())).toEqual([{ name: "Viewer", source: "viewer/setup.exe", arguments: "/S", uninstallArguments: "/S /uninstall", repairArguments: "/S /repair" }]));
  });
});
