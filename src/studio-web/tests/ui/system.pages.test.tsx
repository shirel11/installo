import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it } from "vitest";
import type { PageId } from "../../src/doc/nav";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { autoExpandMore } from "./helpers";
import { PROJECT, renderWithStub } from "./rpcStub";

const docOf = (text: string) => new YamlDoc(text);
const T = 20000;

// "Show advanced" and the open state of "More options" are remembered in localStorage between tests.
beforeEach(() => window.localStorage.clear());

type Harness = Awaited<ReturnType<typeof renderWithStub>>;

/** Opens a page of System changes (or the look page), optionally with Advanced on and every "More options" open. */
async function open(h: Harness, page: PageId, advanced = false) {
  await act(async () => {
    h.store.navigatePage(page);
    if (advanced) h.store.setAdvanced(true);
  });
  if (advanced) autoExpandMore();
}

/** Types into the field with the label, then leaves it so the edit is committed. */
async function fill(root: HTMLElement | Document, label: string | RegExp, value: string) {
  const scope = root instanceof Document ? within(root.body) : within(root);
  const box = await scope.findByRole("textbox", { name: label }, { timeout: T });
  await userEvent.clear(box);
  await userEvent.type(box, value);
  await userEvent.tab();
}

const group = (name: string | RegExp) => screen.findByRole("group", { name }, { timeout: T });
const BIN = "files:\n  - source: bin/App.exe\n";

describe("Services page", () => {
  it("adds a service with a program picked from the project files and friendly choices", async () => {
    const h = await renderWithStub(PROJECT(BIN));
    await open(h, "services");
    expect(await screen.findByText(/No services yet/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Add a service" }));
    const card = await group("AcmeTool");
    await waitFor(() => expect(docOf(h.text()).get(["services"])).toEqual([{ name: "AcmeTool", executable: "App.exe", start: "auto" }]));
    expect(within(card).getByText(/App\.exe . Automatically . Local Service/)).toBeInTheDocument();
    // The program comes from the files the project installs.
    expect(document.querySelector("#service-programs option")).toHaveAttribute("value", "App.exe");
  });

  it("offers Local Service, Network Service, Local System, a virtual account and a user account", async () => {
    const h = await renderWithStub(PROJECT(BIN + "services:\n  - name: Svc\n    executable: App.exe\n"));
    await open(h, "services");
    const card = await group("Svc");
    const runsAs = within(card).getByRole("combobox", { name: /^Runs as/ });
    expect(within(runsAs).getAllByRole("option").map((o) => o.textContent)).toEqual([
      "Local Service (limited, recommended)",
      "Network Service (limited, can use the network as the computer)",
      "Local System (full rights on this computer)",
      "Its own service account (no password)",
      "A user account",
    ]);
    await userEvent.selectOptions(runsAs, "Local System (full rights on this computer)");
    await waitFor(() => expect(docOf(h.text()).get(["services", 0, "account"])).toBe("LocalSystem"));
    await userEvent.selectOptions(runsAs, "Its own service account (no password)");
    await waitFor(() => expect(docOf(h.text()).get(["services", 0, "account"])).toBe("NT SERVICE\\Svc"));
    await userEvent.selectOptions(runsAs, "Local Service (limited, recommended)");
    await waitFor(() => expect(docOf(h.text()).has(["services", 0, "account"])).toBe(false));
  });

  it("a user account asks for a password property name and never stores a typed password", async () => {
    const h = await renderWithStub(PROJECT(BIN + "services:\n  - name: Svc\n    executable: App.exe\n"));
    await open(h, "services");
    const card = await group("Svc");
    expect(within(card).queryByRole("textbox", { name: /^Password property/ })).toBeNull();
    await userEvent.selectOptions(within(card).getByRole("combobox", { name: /^Runs as/ }), "A user account");
    await fill(card, /^User account/, "CONTOSO\\svc");
    await waitFor(() => expect(docOf(h.text()).get(["services", 0, "account"])).toBe("CONTOSO\\svc"));
    await fill(card, /^Password property/, "SVC_PASSWORD");
    await waitFor(() => expect(docOf(h.text()).get(["services", 0, "password"])).toBe("[SVC_PASSWORD]"));
    await fill(card, /^Password property/, "my secret pass");
    expect(await within(card).findByText(/Use letters, digits and underscores/)).toBeInTheDocument();
    expect(h.text()).not.toContain("my secret pass");
  });

  it("recovery actions are chosen in plain words and written under recovery", async () => {
    const h = await renderWithStub(PROJECT(BIN + "services:\n  - name: Svc\n    executable: App.exe\n"));
    await open(h, "services", true);
    const card = await group("Svc");
    await userEvent.selectOptions(within(card).getByRole("combobox", { name: /^If it crashes the first time/ }), "Restart the service");
    await userEvent.selectOptions(within(card).getByRole("combobox", { name: /^If it crashes a second time/ }), "Run a program");
    await fill(card, /^Program to run/, "notify.exe");
    await fill(card, /^Wait before acting/, "30");
    await waitFor(() =>
      expect(docOf(h.text()).get(["services", 0, "recovery"])).toEqual({ first: "restart", second: "run", command: "notify.exe", restartDelaySeconds: 30 }),
    );
  }, T);

  it("a wrong number stays in the field with an error and is never written", async () => {
    const h = await renderWithStub(PROJECT(BIN + "services:\n  - name: Svc\n    executable: App.exe\n"));
    await open(h, "services", true);
    const card = await group("Svc");
    await fill(card, /^Wait before acting/, "abc");
    await fill(card, /^Forget crashes after/, "-3");
    expect(within(card).getByRole("textbox", { name: /^Wait before acting/ })).toHaveValue("abc");
    expect(within(card).getAllByText(/whole number/i).length).toBeGreaterThan(0);
    expect(docOf(h.text()).get(["services", 0, "recovery"])).toBeUndefined();
  }, T);

  it("a literal password already in the file is never shown", async () => {
    const h = await renderWithStub(PROJECT(BIN + "services:\n  - name: Svc\n    executable: App.exe\n    account: CONTOSO\\svc\n    password: hunter2\n"));
    await open(h, "services");
    const card = await group("Svc");
    expect(await within(card).findByText(/stored in the MSI in clear text/)).toBeInTheDocument();
    expect(card.textContent).not.toContain("hunter2");
    expect(within(card).getByRole("textbox", { name: /^Password property/ })).toHaveValue("");
  });

  it("keeps comments, shows the rare keys under More options, and removes the service", async () => {
    const yaml = PROJECT(BIN + "services:\n  # background worker\n  - name: Svc   # short name\n    executable: App.exe\n");
    const h = await renderWithStub(yaml);
    await open(h, "services");
    const card = await group("Svc");
    expect(screen.queryByRole("textbox", { name: /^Display name/ })).toBeNull();
    await userEvent.selectOptions(within(card).getByRole("combobox", { name: /^Starts/ }), "Manually");
    await waitFor(() => expect(docOf(h.text()).get(["services", 0, "start"])).toBe("manual"));
    expect(h.text()).toContain("# background worker");
    expect(h.text()).toContain("# short name");
    await open(h, "services", true);
    await fill(await group("Svc"), /^Display name/, "Acme Worker");
    await waitFor(() => expect(docOf(h.text()).get(["services", 0, "displayName"])).toBe("Acme Worker"));
    await userEvent.click(await screen.findByRole("button", { name: "Remove Acme Worker" }));
    await waitFor(() => expect(docOf(h.text()).has(["services"])).toBe(false));
  });
});

describe("Registry page", () => {
  it("adds a key, then a value of the selected key", async () => {
    const h = await renderWithStub(PROJECT(BIN));
    await open(h, "registry");
    expect(await screen.findByText(/No registry values yet/)).toBeInTheDocument();
    const form = await screen.findByRole("group", { name: "Add key" });
    await userEvent.type(within(form).getByRole("textbox", { name: "Key" }), "Software\\Acme\\Agent");
    await userEvent.click(within(form).getByRole("button", { name: "Add key" }));
    expect(await screen.findByRole("heading", { level: 4, name: "HKLM\\Software\\Acme\\Agent" })).toBeInTheDocument();
    expect(screen.getByText(/This key has no values yet/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Add a registry value" }));
    await waitFor(() => expect(docOf(h.text()).get(["registry"])).toEqual([{ root: "HKLM", key: "Software\\Acme\\Agent", value: "" }]));
    await fill(document, /^Name of value/, "Channel");
    await fill(document, /^Data of value Channel/, "stable");
    await waitFor(() => expect(docOf(h.text()).get(["registry"])).toEqual([{ root: "HKLM", key: "Software\\Acme\\Agent", name: "Channel", value: "stable" }]));
    await userEvent.selectOptions(screen.getByRole("combobox", { name: /^Type of value Channel/ }), "Number (32 bit)");
    await waitFor(() => expect(docOf(h.text()).get(["registry", 0, "type"])).toBe("dword"));
  });

  it("shows keys as a tree and the values of the key you select", async () => {
    const yaml = PROJECT(BIN + "registry:\n  - root: HKLM\n    key: Software\\Acme\\Agent\n    name: Channel\n    value: stable\n  - root: HKLM\n    key: Software\\Acme\\Other\n    name: Mode\n    value: fast\n  - root: HKCU\n    key: Software\\Acme\n    value: x\n");
    const h = await renderWithStub(yaml);
    await open(h, "registry");
    const tree = await screen.findByRole("tree", { name: "Registry keys" });
    expect(within(tree).getAllByRole("treeitem").map((i) => i.textContent).join("|")).toContain("Agent");
    // The first key is selected, its values are listed, and another key's values are not.
    const first = await screen.findAllByRole("textbox", { name: /^Data of value/ });
    expect(first).toHaveLength(1);
    await userEvent.click(within(tree).getByText("Other"));
    expect(await screen.findByRole("textbox", { name: "Data of value Mode" })).toHaveValue("fast");
    await fill(document, /^Data of value Mode/, "slow");
    await waitFor(() => expect(h.text()).toBe(yaml.replace("value: fast", "value: slow")));
  });

  it("removes a value and a whole key with its values", async () => {
    const h = await renderWithStub(PROJECT(BIN + "registry:\n  - root: HKLM\n    key: Software\\Acme\n    name: A\n    value: 1\n  - root: HKLM\n    key: Software\\Acme\n    name: B\n    value: 2\n  - root: HKU\n    key: Software\\Other\n    value: 3\n"));
    await open(h, "registry");
    await userEvent.click(await screen.findByRole("button", { name: "Remove A" }));
    await waitFor(() => expect(docOf(h.text()).get(["registry"])).toHaveLength(2));
    await userEvent.click(await screen.findByRole("button", { name: "Remove key HKLM\\Software\\Acme and its values" }));
    await waitFor(() => expect(docOf(h.text()).get(["registry"])).toEqual([{ root: "HKU", key: "Software\\Other", value: 3 }]));
  });

  it("imports a .reg file into entries and says what it skipped", async () => {
    const h = await renderWithStub(PROJECT(BIN));
    await open(h, "registry");
    const reg = ["Windows Registry Editor Version 5.00", "", "[HKEY_LOCAL_MACHINE\\SOFTWARE\\Acme]", '"Name"="Agent"', '"Count"=dword:00000002', '"Gone"=-', ""].join("\r\n");
    const input = (await screen.findByLabelText(".reg file to import")) as HTMLInputElement;
    await userEvent.upload(input, new File([reg], "acme.reg", { type: "text/plain" }));
    await waitFor(
      () =>
        expect(docOf(h.text()).get(["registry"])).toEqual([
          { root: "HKLM", key: "SOFTWARE\\Acme", name: "Name", value: "Agent" },
          { root: "HKLM", key: "SOFTWARE\\Acme", name: "Count", value: 2, type: "dword" },
        ]),
      { timeout: T },
    );
    expect(await screen.findByText("Added 2 values, 0 were already there, 1 could not be used (deleted keys or values, empty keys).")).toBeInTheDocument();
  });

  it("importing a .reg file whose values are already there adds nothing", async () => {
    const h = await renderWithStub(PROJECT(BIN + "registry:\n  - root: HKLM\n    key: SOFTWARE\\Acme\n    name: Name\n    value: Agent\n"));
    await open(h, "registry");
    const reg = ["Windows Registry Editor Version 5.00", "", "[HKEY_LOCAL_MACHINE\\SOFTWARE\\Acme]", '"Name"="Other"', ""].join("\r\n");
    await userEvent.upload((await screen.findByLabelText(".reg file to import")) as HTMLInputElement, new File([reg], "acme.reg", { type: "text/plain" }));
    expect(await screen.findByText(/Added 0 values, 1 were already there, 0 could not be used/, undefined, { timeout: T })).toBeInTheDocument();
    expect(docOf(h.text()).get(["registry"])).toHaveLength(1);
  });

  it("environment variables: a PATH shortcut, edits that keep comments, and removal of the last one", async () => {
    const yaml = PROJECT(BIN + "# keep me\nenvironment:\n  - name: ACME_HOME   # home\n    value: C:\\Acme\n");
    const h = await renderWithStub(yaml);
    await open(h, "registry");
    const card = await group("ACME_HOME");
    expect(within(card).getByText(/Sets to . C:\\Acme/)).toBeInTheDocument();
    await fill(card, /^Value/, "D:\\Acme");
    await waitFor(() => expect(h.text()).toBe(yaml.replace("C:\\Acme", "D:\\Acme")));
    await userEvent.click(screen.getByRole("button", { name: "Add the install folder to PATH" }));
    await waitFor(() => expect(docOf(h.text()).get(["environment", 1])).toEqual({ name: "PATH", value: "[INSTALLDIR]", action: "append" }));
    expect(await screen.findByText(/Adds at the end . \[INSTALLDIR\]/)).toBeInTheDocument();
    await open(h, "registry", true);
    await userEvent.selectOptions(await within(await group("ACME_HOME")).findByRole("combobox", { name: /^For/ }), "The current user");
    await waitFor(() => expect(docOf(h.text()).get(["environment", 0, "system"])).toBe(false));
    await userEvent.click(screen.getByRole("button", { name: "Remove ACME_HOME" }));
    await userEvent.click(await screen.findByRole("button", { name: "Remove PATH" }));
    await waitFor(() => expect(docOf(h.text()).has(["environment"])).toBe(false));
  });
});

describe("Firewall and network page", () => {
  it("adds a rule with friendly direction, protocol and network choices, and asks for a program or a port", async () => {
    const h = await renderWithStub(PROJECT(BIN));
    await open(h, "firewall");
    expect(await screen.findByText(/No firewall rules yet/)).toBeInTheDocument();
    expect(screen.getByText(/No URL reservations yet/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Add a firewall rule" }));
    const card = await group("Rule 1");
    expect(await within(card).findByText("A rule needs a program, a port, a service, an ICMP protocol or remote addresses.")).toBeInTheDocument();
    await fill(card, /^Rule name/, "Acme web");
    await fill(await group("Acme web"), /^Port/, "8080");
    const rule = await group("Acme web");
    await waitFor(() => expect(docOf(h.text()).get(["firewall", 0])).toMatchObject({ name: "Acme web", protocol: "tcp", direction: "in" }));
    expect(await within(rule).findByText(/Incoming . TCP . port 8080/)).toBeInTheDocument();
    await userEvent.selectOptions(within(rule).getByRole("combobox", { name: /^Direction/ }), "Outgoing");
    await userEvent.selectOptions(within(rule).getByRole("combobox", { name: /^Protocol/ }), "UDP");
    await waitFor(() => expect(docOf(h.text()).get(["firewall", 0])).toMatchObject({ protocol: "udp", direction: "out" }));
    expect(await within(rule).findByText(/Outgoing . UDP . port 8080/)).toBeInTheDocument();
  });

  it("network profiles are check boxes; all three is the default and removes the key", async () => {
    const h = await renderWithStub(PROJECT(BIN + "firewall:\n  - name: Rule\n    port: 80\n    protocol: tcp\n    direction: in\n"));
    await open(h, "firewall", true);
    const card = await group("Rule");
    expect(within(card).getByRole("checkbox", { name: "Public networks" })).toBeChecked();
    await userEvent.click(within(card).getByRole("checkbox", { name: "Public networks" }));
    await waitFor(() => expect(docOf(h.text()).get(["firewall", 0, "profiles"])).toBe("domain,private"));
    await userEvent.click(within(card).getByRole("checkbox", { name: "Domain networks" }));
    await waitFor(() => expect(docOf(h.text()).get(["firewall", 0, "profiles"])).toBe("private"));
    // The last network cannot be unchecked: a rule must apply somewhere.
    await userEvent.click(within(card).getByRole("checkbox", { name: "Private networks" }));
    expect(docOf(h.text()).get(["firewall", 0, "profiles"])).toBe("private");
    await userEvent.click(within(card).getByRole("checkbox", { name: "Domain networks" }));
    await userEvent.click(within(card).getByRole("checkbox", { name: "Public networks" }));
    await waitFor(() => expect(docOf(h.text()).has(["firewall", 0, "profiles"])).toBe(false));
  });

  it("adds a URL reservation", async () => {
    const h = await renderWithStub(PROJECT(BIN));
    await open(h, "firewall");
    await userEvent.click(await screen.findByRole("button", { name: "Add a URL reservation" }));
    await waitFor(() => expect(docOf(h.text()).get(["urlReservations"])).toEqual([{ url: "http://+:8080/" }]));
    expect(await screen.findByText("Open to the account of the first service")).toBeInTheDocument();
  });
});

describe("Scheduled tasks page", () => {
  it("adds a task and shows where it is defined", async () => {
    const h = await renderWithStub(PROJECT(BIN));
    await open(h, "tasks");
    expect(await screen.findByText(/No scheduled tasks yet/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Add a scheduled task" }));
    await fill(await group("Task 1"), /^Task folder and name/, "\\Acme\\Updater");
    await fill(await group("\\Acme\\Updater"), /^Task Scheduler XML file/, "tasks/updater.xml");
    await waitFor(() => expect(docOf(h.text()).get(["scheduledTasks"])).toEqual([{ path: "\\Acme\\Updater", definition: "tasks/updater.xml" }]));
    expect(await screen.findByText("Defined in tasks/updater.xml")).toBeInTheDocument();
  });
});

describe("Permissions page", () => {
  const YAML = PROJECT(BIN + "permissions:\n  # data folder\n  - path: data   # shared\n    grant:\n      Users: modify\n      Administrators: [full]\n  - service: Svc\n    grant:\n      Users: start-stop\n");

  it("is a table with one row per account and Read, Modify and Full control choices", async () => {
    const h = await renderWithStub(YAML);
    await open(h, "permissions");
    const table = await screen.findByRole("table", { name: "Permissions" });
    expect(within(table).getAllByRole("row")).toHaveLength(4);
    const users = within(table).getByRole("row", { name: "data: Users" });
    expect(within(users).getByRole("radio", { name: "Modify" })).toBeChecked();
    expect(within(users).getByRole("radio", { name: "Read" })).not.toBeChecked();
    const admins = within(table).getByRole("row", { name: "data: Administrators" });
    expect(within(admins).getByRole("radio", { name: "Full control" })).toBeChecked();
    // A service has its own levels.
    const svc = within(table).getByRole("row", { name: "Svc: Users" });
    expect(within(svc).getAllByRole("radio").map((r) => r.getAttribute("value"))).toEqual(["start-stop", "full"]);
    await userEvent.click(within(users).getByRole("radio", { name: "Read" }));
    await waitFor(() => expect(docOf(h.text()).get(["permissions", 0, "grant", "Users"])).toBe("read"));
    expect(h.text()).toContain("# data folder");
    expect(h.text()).toContain("# shared");
  });

  it("changes the account, adds an account to the same target, and removes rows", async () => {
    const h = await renderWithStub(YAML);
    await open(h, "permissions");
    const table = await screen.findByRole("table", { name: "Permissions" });
    const row = within(table).getByRole("row", { name: "data: Users" });
    const account = within(row).getByRole("textbox", { name: /^Account for/ });
    await userEvent.clear(account);
    await userEvent.type(account, "Authenticated Users");
    await userEvent.tab();
    await waitFor(() => expect(Object.keys(docOf(h.text()).get(["permissions", 0, "grant"]) as object)).toEqual(["Authenticated Users", "Administrators"]));
    await userEvent.click(within(within(table).getByRole("row", { name: "data: Authenticated Users" })).getByRole("button", { name: "Add an account" }));
    await waitFor(() => expect(Object.keys(docOf(h.text()).get(["permissions", 0, "grant"]) as object)).toEqual(["Authenticated Users", "Administrators", "Users"]));
    await userEvent.click(screen.getByRole("button", { name: "Remove data: Users" }));
    await waitFor(() => expect(Object.keys(docOf(h.text()).get(["permissions", 0, "grant"]) as object)).toEqual(["Authenticated Users", "Administrators"]));
    // The last account of a target takes the target with it.
    await userEvent.click(screen.getByRole("button", { name: "Remove Svc: Users" }));
    await waitFor(() => expect(docOf(h.text()).get(["permissions"])).toHaveLength(1));
  });

  it("adds a permission and switches the target between folder, registry key and service", async () => {
    const h = await renderWithStub(PROJECT(BIN));
    await open(h, "permissions");
    expect(await screen.findByText(/No permissions yet/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Add a permission" }));
    await waitFor(() => expect(docOf(h.text()).get(["permissions"])).toEqual([{ path: "", grant: { Users: "read" } }]));
    await fill(document, /^Folder or file/, "data");
    await userEvent.selectOptions(await screen.findByRole("combobox", { name: /^Kind of data/ }), "A registry key");
    await waitFor(() => expect(docOf(h.text()).get(["permissions", 0])).toEqual({ registry: "data", grant: { Users: "read" } }));
  });

  it("shows a detailed right as Custom until a level is picked", async () => {
    const h = await renderWithStub(PROJECT(BIN + "permissions:\n  - path: data\n    grant:\n      Users: [read, execute]\n"));
    await open(h, "permissions");
    const row = await screen.findByRole("row", { name: "data: Users" });
    expect(within(row).getByText(/Custom: read, execute/)).toBeInTheDocument();
    for (const r of within(row).getAllByRole("radio")) expect(r).not.toBeChecked();
    await userEvent.click(within(row).getByRole("radio", { name: "Full control" }));
    await waitFor(() => expect(docOf(h.text()).get(["permissions", 0, "grant", "Users"])).toBe("full"));
  });

  it("raw SDDL lives under More options", async () => {
    const h = await renderWithStub(PROJECT(BIN + "permissions:\n  - path: data\n    sddl: D:(A;;FA;;;BA)\n"));
    await open(h, "permissions");
    expect(screen.queryByRole("textbox", { name: /^SDDL/ })).toBeNull();
    await open(h, "permissions", true);
    const box = await screen.findByRole("textbox", { name: /^SDDL/ }, { timeout: T });
    expect(box).toHaveValue("D:(A;;FA;;;BA)");
    await userEvent.click(screen.getByRole("button", { name: "Add an SDDL permission" }));
    await waitFor(() => expect(docOf(h.text()).get(["permissions", 1])).toEqual({ path: "", sddl: "" }));
  });
});

describe("Config files and scripts page", () => {
  it("adds a config edit with the file picked from the project", async () => {
    const h = await renderWithStub(PROJECT("files:\n  - source: bin/appsettings.json\n"));
    await open(h, "scripts");
    await userEvent.click(await screen.findByRole("button", { name: "Add a config edit" }));
    await waitFor(() => expect(docOf(h.text()).get(["configEdits"])).toEqual([{ file: "appsettings.json", path: "" }]));
    const card = await group("appsettings.json");
    await fill(card, /^Path inside the file/, "/Logging/Level");
    await fill(await group("appsettings.json"), /^New value/, "[[LOG_LEVEL]");
    await waitFor(() => expect(docOf(h.text()).get(["configEdits"])).toEqual([{ file: "appsettings.json", path: "/Logging/Level", value: "[LOG_LEVEL]" }]));
    expect(await screen.findByText("/Logging/Level \u00b7 = [LOG_LEVEL]")).toBeInTheDocument();
  });

  it("a script has friendly phases, and explains why the undo script matters", async () => {
    const h = await renderWithStub(PROJECT("files:\n  - source: scripts/setup.ps1\n    target: scripts\n  - source: scripts/undo.ps1\n    target: scripts\n"));
    await open(h, "scripts");
    expect(await screen.findByText(/No scripts yet/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Add a script" }));
    await waitFor(() => expect(docOf(h.text()).get(["scripts"])).toEqual([{ run: "scripts/setup.ps1" }]));
    const script = await group("scripts/setup.ps1");
    expect(within(script).getByText(/No undo script/)).toBeInTheDocument();
    expect(within(script).getByText(/Windows rolls back and runs this file to undo/)).toBeInTheDocument();
    expect(within(script).getByRole("checkbox", { name: "Installing" })).toBeChecked();
    await userEvent.click(within(script).getByRole("checkbox", { name: "Upgrading from an older version" }));
    await waitFor(() => expect(docOf(h.text()).get(["scripts", 0, "when"])).toEqual(["install", "upgrade"]));
    expect(within(script).getByText(/runs twice/)).toBeInTheDocument();
    await userEvent.click(within(script).getByRole("checkbox", { name: "Installing" }));
    await userEvent.click(within(script).getByRole("checkbox", { name: "Uninstalling" }));
    await waitFor(() => expect(docOf(h.text()).get(["scripts", 0, "when"])).toEqual(["upgrade", "uninstall"]));
    await userEvent.click(within(script).getByRole("checkbox", { name: "Upgrading from an older version" }));
    await userEvent.click(within(script).getByRole("checkbox", { name: "Uninstalling" }));
    await waitFor(() => expect(docOf(h.text()).has(["scripts", 0, "when"])).toBe(false));
    const undo = within(script).getByRole("combobox", { name: /^Undo script/ });
    await userEvent.type(undo, "scripts/undo.ps1");
    await userEvent.tab();
    await waitFor(() => expect(docOf(h.text()).get(["scripts", 0, "rollback"])).toBe("scripts/undo.ps1"));
    expect(await within(await group("scripts/setup.ps1")).findByText(/Has an undo script/)).toBeInTheDocument();
    await userEvent.click(within(await group("scripts/setup.ps1")).getByRole("checkbox", { name: /does not stop the install/ }));
    await waitFor(() => expect(docOf(h.text()).get(["scripts", 0, "ignoreExitCode"])).toBe(true));
  });

  it("keeps comments and the rare keys are under More options", async () => {
    const yaml = PROJECT("files: [a/]\nscripts:\n  # warm up\n  - run: warm.ps1   # first\n    arguments: -Fast\n    when: repair\n");
    const h = await renderWithStub(yaml);
    await open(h, "scripts");
    const card = await group("warm.ps1");
    expect(within(card).getByRole("checkbox", { name: "Repairing" })).toBeChecked();
    expect(within(card).getByRole("checkbox", { name: "Installing" })).not.toBeChecked();
    await fill(card, /^Arguments/, "-Slow");
    await waitFor(() => expect(h.text()).toBe(yaml.replace("-Fast", "-Slow")));
    expect(screen.queryByRole("textbox", { name: /^Extra condition/ })).toBeNull();
    await open(h, "scripts", true);
    await fill(await group("warm.ps1"), /^Extra condition/, "NOT REMOVE");
    await fill(await group("warm.ps1"), /^Arguments of the undo script/, "-Undo");
    await waitFor(() => expect(docOf(h.text()).get(["scripts", 0])).toMatchObject({ condition: "NOT REMOVE", rollbackArguments: "-Undo" }));
    await userEvent.click(screen.getByRole("button", { name: "Remove warm.ps1" }));
    await waitFor(() => expect(docOf(h.text()).has(["scripts"])).toBe(false));
  });
});

describe("Drivers page", () => {
  it("adds a driver from the project files and says it needs an all users install", async () => {
    const h = await renderWithStub(PROJECT("files:\n  - source: drv/device.inf\n    target: drv\n"));
    await open(h, "drivers");
    expect(await screen.findByText(/Drivers need an install for all users/)).toBeInTheDocument();
    expect(screen.getByText(/No drivers yet/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Add a driver" }));
    await waitFor(() => expect(docOf(h.text()).get(["drivers"])).toEqual([{ inf: "drv/device.inf" }]));
    expect(await screen.findByText("Added with the product, removed on uninstall")).toBeInTheDocument();
    await open(h, "drivers", true);
    await fill(await group("drv/device.inf"), /^Feature/, "Tools");
    await waitFor(() => expect(docOf(h.text()).get(["drivers", 0])).toEqual({ inf: "drv/device.inf", feature: "Tools" }));
  });

  it("warns when the project installs for the current user only", async () => {
    const h = await renderWithStub(PROJECT("scope: perUser\nfiles: [a/]\n"));
    await open(h, "drivers");
    expect(await screen.findByText(/installs for the current user only/)).toBeInTheDocument();
  });
});

describe("Upgrades and properties page", () => {
  it("explains each switch, writes it, and keeps the baseline under More options", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "upgrades");
    expect(await screen.findByText(/No extra properties yet/)).toBeInTheDocument();
    expect(screen.getByText(/Off \(recommended\): installing an older version stops/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("checkbox", { name: /older version/ }));
    await waitFor(() => expect(docOf(h.text()).get(["upgrade"])).toEqual({ allowDowngrade: true }));
    await open(h, "upgrades", true);
    await fill(document, /^Previous release/, "releases\\Acme-1.0.0.msi");
    await waitFor(() => expect(docOf(h.text()).get(["upgrade", "baseline"])).toBe("releases\\Acme-1.0.0.msi"));
    await userEvent.click(screen.getByRole("checkbox", { name: /older version/ }));
    await waitFor(() => expect(docOf(h.text()).has(["upgrade", "allowDowngrade"])).toBe(false));
    expect(docOf(h.text()).get(["upgrade", "baseline"])).toBe("releases\\Acme-1.0.0.msi");
  });

  it("chooses what an upgrade replaces: default all files, changed writes the key, back removes it", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "upgrades");
    const select = (await screen.findByRole("combobox", { name: /When upgrading, replace/ })) as HTMLSelectElement;
    expect(select.selectedOptions[0]?.textContent).toBe("All files (remove the old version first)");
    await userEvent.selectOptions(select, "Only files that changed");
    await waitFor(() => expect(docOf(h.text()).get(["upgrade"])).toEqual({ replace: "changed" }));
    await userEvent.selectOptions(select, "All files (remove the old version first)");
    await waitFor(() => expect(docOf(h.text()).has(["upgrade", "replace"])).toBe(false));
  });

  it("shows replace: changed as selected and warns when combined with allowDowngrade", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\nupgrade:\n  replace: changed\n  allowDowngrade: true\n"));
    await open(h, "upgrades");
    const select = (await screen.findByRole("combobox", { name: /When upgrading, replace/ })) as HTMLSelectElement;
    expect(select.selectedOptions[0]?.textContent).toBe("Only files that changed");
    expect(screen.getByText(/cannot be combined with installing an older version/)).toBeInTheDocument();
  });

  it("adds, renames, edits and removes a property; refuses bad and taken names; keeps comments", async () => {
    const yaml = PROJECT("files: [a/]\n# keep me\nproperties:\n  # the server\n  SERVER: db1   # prod\n  PORT: 5432\n");
    const h = await renderWithStub(yaml);
    await open(h, "upgrades");
    await fill(await group("SERVER"), /^Value$/, "db2");
    await waitFor(() => expect(h.text()).toBe(yaml.replace("db1", "db2")));
    expect(h.text()).toContain("# the server");
    const port = await group("PORT");
    await fill(port, /^Property name/, "SERVER");
    expect(await within(port).findByText("Another entry already has this name.")).toBeInTheDocument();
    await fill(port, /^Property name/, "bad name");
    expect(await within(port).findByText(/Use letters, digits, dots and underscores/)).toBeInTheDocument();
    await fill(port, /^Property name/, "DB_PORT");
    await waitFor(() => expect(Object.keys(docOf(h.text()).get(["properties"]) as object)).toEqual(["SERVER", "DB_PORT"]));
    await userEvent.click(screen.getByRole("button", { name: "Add a property" }));
    await waitFor(() => expect(Object.keys(docOf(h.text()).get(["properties"]) as object)).toEqual(["SERVER", "DB_PORT", "NEW_PROPERTY"]));
    await userEvent.click(screen.getByRole("button", { name: "Remove NEW_PROPERTY" }));
    await userEvent.click(screen.getByRole("button", { name: "Remove SERVER" }));
    await userEvent.click(await screen.findByRole("button", { name: "Remove DB_PORT" }));
    await waitFor(() => expect(docOf(h.text()).has(["properties"])).toBe(false));
  });

  it("warns that a property that looks like a secret is stored in clear text", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\nproperties:\n  DB_PASSWORD: x\n"));
    await open(h, "upgrades");
    expect(await screen.findByText(/stored in the MSI as plain text/)).toBeInTheDocument();
  });
});

describe("Advanced pages", () => {
  it("fonts, certificates, INI files and event logs live on one page; a certificate password is a property name only", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\neventLogs:\n  - source: Acme\n    messageFile: dotnet\ncertificates:\n  - file: certs/app.pfx\n    store: my\n    passwordProperty: hunter2\n"));
    await open(h, "misc", true);
    const card = await group("certs/app.pfx");
    expect(await within(card).findByText(/not a property name, possibly a password/)).toBeInTheDocument();
    expect(card.textContent).not.toContain("hunter2");
    await fill(card, /^Password property/, "CERT_PASSWORD");
    await waitFor(() => expect(docOf(h.text()).get(["certificates", 0, "passwordProperty"])).toBe("CERT_PASSWORD"));
    expect(h.text()).not.toContain("hunter2");
    await userEvent.click(await screen.findByRole("button", { name: "Add a font" }));
    await fill(await group("Font 1"), /^Font file/, "fonts/Acme.ttf");
    await waitFor(() => expect(docOf(h.text()).get(["fonts"])).toEqual([{ file: "fonts/Acme.ttf" }]));
    const evt = await group("Acme");
    await userEvent.type(within(evt).getByRole("textbox", { name: /^Number of categories/ }), "0");
    await userEvent.tab();
    expect(await within(evt).findByText("Use a whole number from 1 to 65535.")).toBeInTheDocument();
    expect(docOf(h.text()).has(["eventLogs", 0, "categoryCount"])).toBe(false);
  });

  it("an advanced page opens when navigated to, even with Advanced off", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "iis");
    expect(await screen.findByRole("heading", { level: 2, name: "IIS" })).toBeInTheDocument();
    expect(await screen.findByRole("button", { name: "Add an application pool" })).toBeInTheDocument();
  });
});
