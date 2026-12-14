import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { axeViolations } from "./helpers";
import { PROJECT, renderWithStub } from "./rpcStub";

const docOf = (text: string) => new YamlDoc(text);

// "Show advanced" is remembered in localStorage between tests.
beforeEach(() => window.localStorage.clear());

/** Types into the field with the label, then leaves it so the edit is committed. */
async function fill(card: HTMLElement, label: string | RegExp, value: string) {
  const box = await within(card).findByRole("textbox", { name: label });
  await userEvent.clear(box);
  await userEvent.type(box, value);
  await userEvent.tab();
}

const open = async (h: Awaited<ReturnType<typeof renderWithStub>>, topic: "behavior" | "build") => act(async () => h.store.navigate(topic));

describe("Behavior screen: upgrade and properties", () => {
  it("shows empty states and writes the upgrade switches and the baseline", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "behavior");
    expect(await screen.findByText(/No extra properties yet/)).toBeInTheDocument();
    expect(screen.getByText(/No scripts yet/)).toBeInTheDocument();
    expect(screen.getByText(/No config edits yet/)).toBeInTheDocument();
    expect(screen.getByText(/No permissions yet/)).toBeInTheDocument();

    await userEvent.click(screen.getByRole("checkbox", { name: /older version/ }));
    await waitFor(() => expect(docOf(h.text()).get(["upgrade"])).toEqual({ allowDowngrade: true }));
    await fill(document.body, /^Previous release/, "releases\\Acme-1.0.0.msi");
    await waitFor(() => expect(docOf(h.text()).get(["upgrade", "baseline"])).toBe("releases\\Acme-1.0.0.msi"));
    await userEvent.click(screen.getByRole("checkbox", { name: /older version/ }));
    await waitFor(() => expect(docOf(h.text()).has(["upgrade", "allowDowngrade"])).toBe(false));
    expect(docOf(h.text()).get(["upgrade", "baseline"])).toBe("releases\\Acme-1.0.0.msi");
  });

  it("adds, renames, edits and removes a property", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "behavior");
    await userEvent.click(await screen.findByRole("button", { name: "Add a property" }));
    const row = await screen.findByRole("group", { name: "NEW_PROPERTY" });
    await fill(row, /^Property name/, "SERVER_NAME");
    await fill(await screen.findByRole("group", { name: "SERVER_NAME" }), /^Value$/, "db1");
    await waitFor(() => expect(docOf(h.text()).get(["properties"])).toEqual({ SERVER_NAME: "db1" }));

    await userEvent.click(screen.getByRole("button", { name: "Add a property" }));
    await fill(await screen.findByRole("group", { name: "NEW_PROPERTY" }), /^Value$/, "7");
    await waitFor(() => expect(docOf(h.text()).get(["properties"])).toEqual({ SERVER_NAME: "db1", NEW_PROPERTY: "7" }));

    await userEvent.click(screen.getByRole("button", { name: "Remove SERVER_NAME" }));
    await waitFor(() => expect(docOf(h.text()).get(["properties"])).toEqual({ NEW_PROPERTY: "7" }));
    await userEvent.click(screen.getByRole("button", { name: "Remove NEW_PROPERTY" }));
    await waitFor(() => expect(docOf(h.text()).has(["properties"])).toBe(false));
    expect(await screen.findByText(/No extra properties yet/)).toBeInTheDocument();
  });

  it("editing a property keeps comments; a taken or badly formed name is refused", async () => {
    const yaml = PROJECT("files: [a/]\n# keep me\nproperties:\n  # the server\n  SERVER: db1   # prod\n  PORT: 5432\n");
    const h = await renderWithStub(yaml);
    await open(h, "behavior");
    await fill(await screen.findByRole("group", { name: "SERVER" }), /^Value$/, "db2");
    await waitFor(() => expect(h.text()).toBe(yaml.replace("db1", "db2")));
    expect(h.text()).toContain("# the server");
    expect(h.text()).toContain("# prod");

    const port = await screen.findByRole("group", { name: "PORT" });
    await fill(port, /^Property name/, "SERVER");
    expect(await within(port).findByText("Another entry already has this name.")).toBeInTheDocument();
    await fill(port, /^Property name/, "bad name");
    expect(await within(port).findByText(/Use letters, digits, dots and underscores/)).toBeInTheDocument();
    expect(Object.keys(docOf(h.text()).get(["properties"]) as object)).toEqual(["SERVER", "PORT"]);

    await fill(port, /^Property name/, "DB_PORT");
    await waitFor(() => expect(Object.keys(docOf(h.text()).get(["properties"]) as object)).toEqual(["SERVER", "DB_PORT"]));
    expect(h.text()).toContain("# the server");
  });

  it("warns that a property that looks like a secret is stored in clear text", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\nproperties:\n  DB_PASSWORD: x\n"));
    await open(h, "behavior");
    expect(await screen.findByText(/stored in the MSI as plain text/)).toBeInTheDocument();
  });
});

describe("Behavior screen: scripts", () => {
  it("adds a script with an inline required check and writes when, exit code and the Advanced keys", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "behavior");
    await userEvent.click(await screen.findByRole("button", { name: "Add a script" }));
    const card = await screen.findByRole("group", { name: "Script 1" });
    await fill(card, /^Installed file to run/, "scripts\\setup.ps1");
    await waitFor(() => expect(docOf(h.text()).get(["scripts"])).toEqual([{ run: "scripts\\setup.ps1" }]));

    const script = await screen.findByRole("group", { name: "scripts\\setup.ps1" });
    expect(within(script).getByRole("checkbox", { name: "Installing" })).toBeChecked();
    await userEvent.click(within(script).getByRole("checkbox", { name: "Uninstalling" }));
    await waitFor(() => expect(docOf(h.text()).get(["scripts", 0, "when"])).toEqual(["install", "uninstall"]));
    await userEvent.click(within(script).getByRole("checkbox", { name: "Installing" }));
    await waitFor(() => expect(docOf(h.text()).get(["scripts", 0, "when"])).toEqual(["uninstall"]));
    await userEvent.click(within(script).getByRole("checkbox", { name: "Uninstalling" }));
    await waitFor(() => expect(docOf(h.text()).has(["scripts", 0, "when"])).toBe(false));

    await userEvent.click(within(script).getByRole("checkbox", { name: /does not stop the install/ }));
    await waitFor(() => expect(docOf(h.text()).get(["scripts", 0, "ignoreExitCode"])).toBe(true));

    await act(async () => h.store.setAdvanced(true));
    await fill(script, /^Extra condition/, "NOT REMOVE");
    await userEvent.click(await within(script).findByRole("checkbox", { name: /Run as the person who installs/ }));
    await waitFor(() => expect(docOf(h.text()).get(["scripts", 0])).toEqual({ run: "scripts\\setup.ps1", ignoreExitCode: true, condition: "NOT REMOVE", impersonate: true }));
  });

  it("editing keeps comments, and removing the last script removes the section", async () => {
    const yaml = PROJECT("files: [a/]\nscripts:\n  # warm up\n  - run: warm.ps1   # first\n    arguments: -Fast\n");
    const h = await renderWithStub(yaml);
    await open(h, "behavior");
    const card = await screen.findByRole("group", { name: "warm.ps1" });
    await fill(card, /^Arguments/, "-Slow");
    await waitFor(() => expect(h.text()).toBe(yaml.replace("-Fast", "-Slow")));
    await userEvent.click(within(card).getByRole("checkbox", { name: "Repairing" }));
    await waitFor(() => expect(docOf(h.text()).get(["scripts", 0, "when"])).toEqual(["install", "repair"]));
    expect(h.text()).toContain("# warm up");
    expect(h.text()).toContain("# first");
    await userEvent.click(screen.getByRole("button", { name: "Remove warm.ps1" }));
    await waitFor(() => expect(docOf(h.text()).has(["scripts"])).toBe(false));
  });
});

describe("Behavior screen: permissions, config edits and the rare sections", () => {
  it("edits a permission: target kind, account rights and unknown right check", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "behavior");
    await userEvent.click(await screen.findByRole("button", { name: "Add a permission" }));
    const card = await screen.findByRole("group", { name: "Permission 1" });
    await fill(card, /^Folder or file/, "data");
    await waitFor(() => expect(docOf(h.text()).get(["permissions"])).toEqual([{ path: "data", grant: { Users: "read" } }]));
    const data = await screen.findByRole("group", { name: "data" });
    await fill(data, /^Rights$/, "read, bogus");
    expect(await within(data).findByText("Unknown right: bogus.")).toBeInTheDocument();
    await fill(data, /^Rights$/, "read, modify");
    await waitFor(() => expect(docOf(h.text()).get(["permissions", 0, "grant", "Users"])).toEqual(["read", "modify"]));
    await userEvent.selectOptions(within(data).getByRole("combobox", { name: /^Applies to/ }), "A registry key");
    await waitFor(() => expect(docOf(h.text()).get(["permissions", 0])).toEqual({ registry: "data", grant: { Users: ["read", "modify"] } }));
  });

  it("adds a config edit", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "behavior");
    await userEvent.click(await screen.findByRole("button", { name: "Add a config edit" }));
    const card = await screen.findByRole("group", { name: "Edit 1" });
    await fill(card, /^Config file/, "appsettings.json");
    await fill(await screen.findByRole("group", { name: /appsettings.json/ }), /^Path inside the file/, "/Logging/Level");
    await fill(await screen.findByRole("group", { name: /appsettings.json/ }), /^New value/, "[[LOG_LEVEL]");
    await waitFor(() => expect(docOf(h.text()).get(["configEdits"])).toEqual([{ file: "appsettings.json", path: "/Logging/Level", value: "[LOG_LEVEL]" }]));
  });

  it("the rare sections are collapsed until Advanced is on or they have entries", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\neventLogs:\n  - source: Acme\n    messageFile: dotnet\n"));
    await open(h, "behavior");
    expect(await screen.findByRole("group", { name: "Acme" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Add a font" })).toBeNull();
    await act(async () => h.store.setAdvanced(true));
    await userEvent.click(await screen.findByRole("button", { name: "Add a font" }));
    await fill(await screen.findByRole("group", { name: "Font 1" }), /^Font file/, "fonts/Acme.ttf");
    await waitFor(() => expect(docOf(h.text()).get(["fonts"])).toEqual([{ file: "fonts/Acme.ttf" }]));
    await userEvent.click(await screen.findByRole("button", { name: "Add an INI edit" }));
    await userEvent.click(await screen.findByRole("button", { name: "Add a URL reservation" }));
    await waitFor(() => expect(docOf(h.text()).get(["urlReservations"])).toEqual([{ url: "http://+:8080/" }]));
    const evt = await screen.findByRole("group", { name: "Acme" });
    const count = await within(evt).findByRole("textbox", { name: /^Number of categories/ });
    await userEvent.type(count, "0");
    await userEvent.tab();
    expect(await within(evt).findByText("Use a whole number from 1 to 65535.")).toBeInTheDocument();
    expect(docOf(h.text()).has(["eventLogs", 0, "categoryCount"])).toBe(false);
    await fill(evt, /^Number of categories/, "3");
    await waitFor(() => expect(docOf(h.text()).get(["eventLogs", 0, "categoryCount"])).toBe(3));
  });

  it("a certificate password is a property name only", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\ncertificates:\n  - file: certs/app.pfx\n    store: my\n    passwordProperty: hunter2\n"));
    await open(h, "behavior");
    const card = await screen.findByRole("group", { name: "certs/app.pfx" });
    expect(await within(card).findByText(/not a property name, possibly a password/)).toBeInTheDocument();
    expect(card.textContent).not.toContain("hunter2");
    const box = within(card).getByRole("textbox", { name: /^Password property/ });
    expect(box).toHaveValue("");
    await userEvent.type(box, "my secret pass");
    await userEvent.tab();
    expect(await within(card).findByText(/Use capital letters, digits/)).toBeInTheDocument();
    await new Promise((r) => setTimeout(r, 600));
    expect(h.text()).toContain("hunter2");
    expect(h.text()).not.toContain("my secret pass");
    await fill(card, /^Password property/, "CERT_PASSWORD");
    await waitFor(() => expect(docOf(h.text()).get(["certificates", 0, "passwordProperty"])).toBe("CERT_PASSWORD"));
    expect(h.text()).not.toContain("hunter2");
  });
});

describe("Build screen: signing and outputs", () => {
  it("picks a signing method, and accepts only an environment variable name for the PFX password", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "build");
    expect(await screen.findByText(/The MSI is not signed/)).toBeInTheDocument();
    await userEvent.selectOptions(screen.getByRole("combobox", { name: /^Signing method/ }), "A PFX file");
    await waitFor(() => expect(docOf(h.text()).get(["signing"])).toEqual({ provider: "pfxFile" }));
    const section = await screen.findByRole("region", { name: "Code signing" });
    await fill(section, /^PFX file/, "certs/code.pfx");
    const env = within(section).getByRole("textbox", { name: /^Password environment variable/ });
    await userEvent.type(env, "p@ss word!");
    await userEvent.tab();
    expect(await within(section).findByText(/Use letters, digits and underscores/)).toBeInTheDocument();
    await new Promise((r) => setTimeout(r, 600));
    expect(h.text()).not.toContain("p@ss");
    await fill(section, /^Password environment variable/, "PFX_PASSWORD");
    await waitFor(() => expect(docOf(h.text()).get(["signing"])).toEqual({ provider: "pfxFile", pfxFile: "certs/code.pfx", pfxPasswordEnv: "PFX_PASSWORD" }));
    await userEvent.selectOptions(screen.getByRole("combobox", { name: /^Signing method/ }), "Do not sign");
    await waitFor(() => expect(docOf(h.text()).has(["signing"])).toBe(false));
  });

  it("a literal password already in the file is never shown", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\nsigning:\n  provider: pfxFile\n  pfxFile: a.pfx\n  pfxPasswordEnv: \"p@ss word!\"\n"));
    await open(h, "build");
    const section = await screen.findByRole("region", { name: "Code signing" });
    expect(await within(section).findByText(/not a variable name, possibly a password/)).toBeInTheDocument();
    expect(section.textContent).not.toContain("p@ss");
    expect(within(section).getByRole("textbox", { name: /^Password environment variable/ })).toHaveValue("");
  });

  it("writes the output switches; guide is on by default", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "build");
    const guide = await screen.findByRole("checkbox", { name: /IT deployment guide/ });
    expect(guide).toBeChecked();
    await userEvent.click(guide);
    await waitFor(() => expect(docOf(h.text()).get(["outputs"])).toEqual({ guide: false }));
    await userEvent.click(screen.getByRole("checkbox", { name: /winget manifests/ }));
    await waitFor(() => expect(docOf(h.text()).get(["outputs", "winget"])).toBe(true));
    expect(await screen.findByText(/winget manifest gets a placeholder/)).toBeInTheDocument();
    await fill(document.body, /^Public download address/, "https://example.com/Acme.msi");
    await waitFor(() => expect(docOf(h.text()).get(["outputs", "wingetInstallerUrl"])).toBe("https://example.com/Acme.msi"));
  });
});

describe("Build screen: variables and profiles", () => {
  it("adds a variable and a profile, edits them and removes them", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "build");
    expect(await screen.findByText(/No variables yet/)).toBeInTheDocument();
    expect(screen.getByText(/No profiles yet/)).toBeInTheDocument();

    await userEvent.click(screen.getByRole("button", { name: "Add a variable" }));
    await fill(await screen.findByRole("group", { name: "NAME" }), /^Variable name/, "server");
    await fill(await screen.findByRole("group", { name: "server" }), /^Default value/, "dev.example.com");
    await waitFor(() => expect(docOf(h.text()).get(["variables"])).toEqual({ server: "dev.example.com" }));

    await userEvent.click(screen.getByRole("button", { name: "Add a profile" }));
    const profile = await screen.findByRole("group", { name: "profile" });
    await waitFor(() => expect(docOf(h.text()).get(["profiles"])).toEqual({ profile: { server: "" } }));
    await fill(profile, /^Profile name/, "prod");
    const prod = await screen.findByRole("group", { name: "prod" });
    expect(within(prod).getByText("installo build --profile prod")).toBeInTheDocument();
    await fill(prod, /^Value in this profile/, "example.com");
    await waitFor(() => expect(docOf(h.text()).get(["profiles"])).toEqual({ prod: { server: "example.com" } }));
    expect(docOf(h.text()).get(["variables"])).toEqual({ server: "dev.example.com" });

    await userEvent.click(screen.getByRole("button", { name: "Remove prod: server" }));
    await waitFor(() => expect(docOf(h.text()).get(["profiles"])).toEqual({ prod: null }));
    expect(await screen.findByText(/This profile replaces nothing yet/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Add an override" }));
    await waitFor(() => expect(docOf(h.text()).get(["profiles", "prod"])).toEqual({ NAME: "" }));
    await userEvent.click(screen.getByRole("button", { name: "Remove prod" }));
    await waitFor(() => expect(docOf(h.text()).has(["profiles"])).toBe(false));
    await userEvent.click(screen.getByRole("button", { name: "Remove server" }));
    await waitFor(() => expect(docOf(h.text()).has(["variables"])).toBe(false));
  });

  it("editing keeps comments and the order of the keys", async () => {
    const yaml = PROJECT("files: [a/]\n# build values\nvariables:\n  server: dev.example.com   # default\n  channel: dev\nprofiles:\n  # for release\n  prod:\n    server: example.com\n    channel: stable   # public\n");
    const h = await renderWithStub(yaml);
    await open(h, "build");
    const row = await screen.findByRole("group", { name: "prod: channel" });
    const nameBox = await within(row).findByRole("combobox", { name: /^Variable/ });
    await userEvent.clear(nameBox);
    await userEvent.type(nameBox, "channel2");
    await userEvent.tab();
    await waitFor(() => expect(h.text()).toContain("channel2: stable"));
    expect(h.text()).toContain("# for release");
    expect(h.text()).toContain("# public");
    await fill(await screen.findByRole("group", { name: "server" }), /^Default value/, "stage.example.com");
    await waitFor(() => expect(h.text()).toContain("server: stage.example.com   # default"));
    expect(h.text()).toContain("# build values");
    expect(Object.keys(docOf(h.text()).get(["variables"]) as object)).toEqual(["server", "channel"]);
  });

  it("refuses a bad or taken name, and warns about a secret-looking variable", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\nvariables:\n  server: a\n  API_TOKEN: abc\n"));
    await open(h, "build");
    const token = await screen.findByRole("group", { name: "API_TOKEN" });
    expect(await within(token).findByText(/use \$\{env:NAME\} instead/)).toBeInTheDocument();
    await fill(token, /^Variable name/, "server");
    expect(await within(token).findByText("Another entry already has this name.")).toBeInTheDocument();
    await fill(token, /^Variable name/, "1bad");
    expect(await within(token).findByText(/Use letters, digits, underscores, dots and hyphens/)).toBeInTheDocument();
    expect(Object.keys(docOf(h.text()).get(["variables"]) as object)).toEqual(["server", "API_TOKEN"]);
  });
});

const FULL = PROJECT(`files: [a/]
upgrade:
  allowSameVersionUpgrade: true
  baseline: releases/old.msi
properties:
  SERVER: db1
  DB_PASSWORD: x
scripts:
  - run: setup.ps1
    when: [install, repair]
configEdits:
  - file: app.json
    path: /A
    value: x
permissions:
  - path: data
    grant:
      Users: [read, modify]
urlReservations:
  - url: http://+:8080/
fonts:
  - file: fonts/a.ttf
certificates:
  - file: a.pfx
    store: my
    passwordProperty: CERT_PASSWORD
iniFiles:
  - file: a.ini
    section: S
    key: K
    value: V
eventLogs:
  - source: Acme
    messageFile: dotnet
    categoryCount: 3
signing:
  provider: pfxFile
  pfxFile: a.pfx
  pfxPasswordEnv: PFX_PASSWORD
outputs:
  winget: true
  sbom: true
variables:
  server: dev
profiles:
  prod:
    server: example.com
`);

describe("axe: populated Behavior and Build screens", () => {
  for (const topic of ["behavior", "build"] as const) {
    it(`${topic} (English, advanced shown)`, async () => {
      const h = await renderWithStub(FULL);
      await act(async () => {
        h.store.navigate(topic);
        h.store.setAdvanced(true);
      });
      await screen.findAllByRole("heading", { level: 2 });
      expect(await axeViolations()).toEqual([]);
    });
    it(`${topic} (Hebrew, right to left)`, async () => {
      const h = await renderWithStub(FULL);
      await act(async () => {
        h.store.setLocale("he");
        h.store.navigate(topic);
        h.store.setAdvanced(true);
      });
      await screen.findAllByRole("heading", { level: 2 });
      expect(document.documentElement.dir).toBe("rtl");
      expect(await axeViolations()).toEqual([]);
    });
  }
});
