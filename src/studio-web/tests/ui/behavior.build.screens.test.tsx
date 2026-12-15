import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { axeViolations, autoExpandMore } from "./helpers";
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

const open = async (h: Awaited<ReturnType<typeof renderWithStub>>, topic: "build") => act(async () => h.store.navigate(topic));

describe("Build screen: signing and outputs", () => {
  it("picks a signing method, and accepts only an environment variable name for the PFX password", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "build");
    expect(await screen.findByText(/The MSI is not signed/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("radio", { name: "A PFX file" }));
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
    await userEvent.click(screen.getByRole("radio", { name: "Do not sign" }));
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
    const guide = await screen.findByRole("switch", { name: /IT deployment guide/ });
    expect(guide).toBeChecked();
    await userEvent.click(guide);
    await waitFor(() => expect(docOf(h.text()).get(["outputs"])).toEqual({ guide: false }));
    await userEvent.click(screen.getByRole("switch", { name: /winget manifests/ }));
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

describe("axe: populated Build screen", () => {
  for (const topic of ["build"] as const) {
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
