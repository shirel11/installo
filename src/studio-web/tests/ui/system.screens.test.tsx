import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { PROJECT, renderWithStub } from "./rpcStub";

const docOf = (text: string) => new YamlDoc(text);

/** Types into the field with the label, then leaves it so the edit is committed. */
async function fill(card: HTMLElement, label: string | RegExp, value: string) {
  const box = await within(card).findByRole("textbox", { name: label });
  await userEvent.clear(box);
  await userEvent.type(box, value);
  await userEvent.tab();
}

describe("Registry screen", () => {
  it("shows an empty state and adds a registry value and an environment variable", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await act(async () => h.store.navigate("registry"));
    expect(await screen.findByText(/No registry values yet/)).toBeInTheDocument();
    expect(screen.getByText(/No environment variables yet/)).toBeInTheDocument();

    await userEvent.click(screen.getByRole("button", { name: "Add a registry value" }));
    const reg = await screen.findByRole("group", { name: "Registry value 1" });
    expect(await within(reg).findByText("This cannot be empty.")).toBeInTheDocument();
    await fill(reg, /^Key/, "Software\\Acme\\Agent");
    await fill(await screen.findByRole("group", { name: /Software/ }), /^Value$/, "1");
    await waitFor(() => expect(docOf(h.text()).get(["registry"])).toEqual([{ root: "HKLM", key: "Software\\Acme\\Agent", value: "1" }]));

    await userEvent.click(screen.getByRole("button", { name: "Add an environment variable" }));
    const env = await screen.findByRole("group", { name: "Variable 1" });
    await fill(env, /^Variable name/, "ACME_HOME");
    await fill(await screen.findByRole("group", { name: "ACME_HOME" }), /^Value/, "C:\\Acme");
    await waitFor(() => expect(docOf(h.text()).get(["environment"])).toEqual([{ name: "ACME_HOME", value: "C:\\Acme" }]));
  });

  it("editing a value keeps comments and other formatting", async () => {
    const yaml = PROJECT("files: [a/]\n# keep me\nregistry:\n  # the channel\n  - root: HKLM   # hive\n    key: Software\\Acme\n    value: stable\nenvironment:\n  - name: PATH\n    value: C:\\Acme\n    action: append\n");
    const h = await renderWithStub(yaml);
    await act(async () => h.store.navigate("registry"));
    const card = await screen.findByRole("group", { name: /Software\\Acme/ });
    await fill(card, /^Value$/, "beta");
    await waitFor(() => expect(h.text()).toBe(yaml.replace("value: stable", "value: beta")));
    expect(h.text()).toContain("# the channel");
    expect(h.text()).toContain("# hive");
    expect(h.text()).toContain("# keep me");
  });

  it("removes an item, and the whole section when it was the last one", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\nenvironment:\n  - name: A\n    value: 1\n  - name: B\n    value: 2\n"));
    await act(async () => h.store.navigate("registry"));
    await userEvent.click(await screen.findByRole("button", { name: "Remove A" }));
    await waitFor(() => expect(docOf(h.text()).get(["environment"])).toEqual([{ name: "B", value: 2 }]));
    await userEvent.click(await screen.findByRole("button", { name: "Remove B" }));
    await waitFor(() => expect(docOf(h.text()).has(["environment"])).toBe(false));
    expect(await screen.findByText(/No environment variables yet/)).toBeInTheDocument();
  });

  it("the Advanced block holds the rare keys", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\nenvironment:\n  - name: A\n    value: x\n"));
    await act(async () => h.store.navigate("registry"));
    await screen.findByRole("group", { name: "A" });
    expect(screen.queryByRole("combobox", { name: /^For/ })).toBeNull();
    await act(async () => h.store.setAdvanced(true));
    await userEvent.selectOptions(await screen.findByRole("combobox", { name: /^For/ }), "The current user");
    await waitFor(() => expect(docOf(h.text()).get(["environment", 0, "system"])).toBe(false));
  });
});

describe("Services screen", () => {
  it("adds a service with an inline required check", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await act(async () => h.store.navigate("services"));
    expect(await screen.findByText(/No services yet/)).toBeInTheDocument();
    expect(screen.getByText(/No scheduled tasks yet/)).toBeInTheDocument();
    expect(screen.getByText(/No firewall rules yet/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Add a service" }));
    const card = await screen.findByRole("group", { name: "Service 1" });
    expect(await within(card).findAllByText("This cannot be empty.")).toHaveLength(2);
    await fill(card, /^Service name/, "AcmeAgent");
    await fill(await screen.findByRole("group", { name: "AcmeAgent" }), /^Program/, "Agent.exe");
    await waitFor(() => expect(docOf(h.text()).get(["services"])).toEqual([{ name: "AcmeAgent", executable: "Agent.exe", start: "auto" }]));
  });

  it("never stores a typed password: only a property reference, and a literal one is replaced", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\nservices:\n  - name: S\n    executable: s.exe\n    account: DOM\\svc\n    password: hunter2\n"));
    await act(async () => h.store.navigate("services"));
    await act(async () => h.store.setAdvanced(true));
    const card = await screen.findByRole("group", { name: "S" });
    expect(await within(card).findByText(/literal password/)).toBeInTheDocument();
    expect(card.textContent).not.toContain("hunter2");
    const box = within(card).getByRole("textbox", { name: /^Password property/ });
    expect(box).toHaveValue("");
    await userEvent.type(box, "SERVICE_PASSWORD");
    await userEvent.tab();
    await waitFor(() => expect(docOf(h.text()).get(["services", 0, "password"])).toBe("[SERVICE_PASSWORD]"));
    expect(h.text()).not.toContain("hunter2");
  });

  it("edits a service and keeps comments; removes it", async () => {
    const yaml = PROJECT("files: [a/]\nservices:\n  # main service\n  - name: S   # id\n    executable: s.exe\n    start: auto\n");
    const h = await renderWithStub(yaml);
    await act(async () => h.store.navigate("services"));
    const card = await screen.findByRole("group", { name: "S" });
    await userEvent.selectOptions(within(card).getByRole("combobox", { name: /^Starts/ }), "Manually");
    await waitFor(() => expect(h.text()).toBe(yaml.replace("start: auto", "start: manual")));
    await userEvent.click(screen.getByRole("button", { name: "Remove S" }));
    await waitFor(() => expect(docOf(h.text()).has(["services"])).toBe(false));
    expect(h.text()).not.toContain("hunter");
  });

  it("firewall rule asks for a program or a port", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\nfirewall:\n  - name: R\n    protocol: tcp\n"));
    await act(async () => h.store.navigate("services"));
    expect(await screen.findByText("A rule needs a program, a port, or both.")).toBeInTheDocument();
    await fill(await screen.findByRole("group", { name: "R" }), /^Port/, "8080");
    await waitFor(() => expect(screen.queryByText("A rule needs a program, a port, or both.")).toBeNull());
    expect(docOf(h.text()).get(["firewall", 0, "port"])).toBe("8080");
  });
});
