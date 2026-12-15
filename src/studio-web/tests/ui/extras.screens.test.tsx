import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import type { PageId } from "../../src/doc/nav";
import { autoExpandMore, axeViolations } from "./helpers";
import { PROJECT, renderWithStub } from "./rpcStub";

const SYSTEM_PAGES = ["iis", "com", "sql", "instances", "misc"];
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

type Harness = Awaited<ReturnType<typeof renderWithStub>>;
const open = async (h: Harness, topic: string, advanced = true) =>
  act(async () => {
    if (SYSTEM_PAGES.includes(topic)) h.store.navigatePage(topic as PageId);
    else h.store.navigate(topic as never);
    h.store.setAdvanced(advanced);
  }).then(() => (advanced ? autoExpandMore() : undefined));

describe("Shortcuts screen: file types", () => {
  it("the new sections are collapsed until Advanced is on or they have entries", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "shortcuts", false);
    await screen.findAllByRole("heading", { level: 2 });
    expect(screen.queryByRole("button", { name: "Add a file type" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Add a protocol" })).toBeNull();
    await act(async () => h.store.setAdvanced(true));
    autoExpandMore();
    expect(await screen.findByRole("button", { name: "Add a file type" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Add a protocol" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Add a menu entry" })).toBeInTheDocument();
  });

  it("an entry shows its section even without Advanced", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\nprotocols:\n  - scheme: acme\n    program: Acme.exe\n"));
    await open(h, "shortcuts", false);
    expect(await screen.findByRole("group", { name: "acme://" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Add a file type" })).toBeNull();
  });

  it("adds, edits and removes a file association", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "shortcuts");
    await userEvent.click(await screen.findByRole("button", { name: "Add a file type" }));
    const card = await screen.findByRole("group", { name: "File type 1" });
    await fill(card, /^Extensions/, ".acme, .acmex");
    await waitFor(() => expect(docOf(h.text()).get(["fileAssociations", 0, "extensions"])).toEqual([".acme", ".acmex"]));
    const named = await screen.findByRole("group", { name: ".acme, .acmex" });
    await fill(named, /^Description/, "Acme document");
    await fill(named, /^Program that opens the files/, "Acme.exe");
    await waitFor(() => expect(docOf(h.text()).get(["fileAssociations"])).toEqual([{ extensions: [".acme", ".acmex"], description: "Acme document", program: "Acme.exe" }]));

    // A single extension is written as text; a missing dot is reported, stays in the field and is not written.
    await fill(named, /^Extensions/, ".acme");
    await waitFor(() => expect(docOf(h.text()).get(["fileAssociations", 0, "extensions"])).toBe(".acme"));
    await fill(await screen.findByRole("group", { name: ".acme" }), /^Extensions/, "acme");
    expect(await screen.findByText(/Start every extension with a dot/)).toBeInTheDocument();
    expect(docOf(h.text()).get(["fileAssociations", 0, "extensions"])).toBe(".acme");
    await fill(await screen.findByRole("group", { name: ".acme" }), /^Extensions/, ".acme");

    // Advanced keys: set as default, an extra verb.
    const card2 = await screen.findByRole("group", { name: ".acme" });
    await userEvent.click(within(card2).getByRole("checkbox", { name: /default app/ }));
    await waitFor(() => expect(docOf(h.text()).get(["fileAssociations", 0, "setAsDefault"])).toBe(true));
    await userEvent.click(within(card2).getByRole("button", { name: "Add an action" }));
    await waitFor(() => expect(docOf(h.text()).get(["fileAssociations", 0, "verbs"])).toEqual([{ name: "print" }]));
    await fill(within(card2).getByRole("group", { name: "print" }), /^Menu text/, "&Print");
    await waitFor(() => expect(docOf(h.text()).get(["fileAssociations", 0, "verbs", 0])).toEqual({ name: "print", label: "&Print" }));
    await userEvent.click(within(card2).getByRole("button", { name: "Remove print" }));
    await waitFor(() => expect(docOf(h.text()).has(["fileAssociations", 0, "verbs"])).toBe(false));

    await userEvent.click(screen.getByRole("button", { name: "Remove .acme" }));
    await waitFor(() => expect(docOf(h.text()).has(["fileAssociations"])).toBe(false));
    expect(await screen.findByText(/No file types yet/)).toBeInTheDocument();
  });

  it("editing a file association keeps comments", async () => {
    const yaml = PROJECT("files: [a/]\n# types\nfileAssociations:\n  # main type\n  - extensions: .acme   # one\n    description: Acme document\n    program: Acme.exe\n");
    const h = await renderWithStub(yaml);
    await open(h, "shortcuts", false);
    await fill(await screen.findByRole("group", { name: ".acme" }), /^Description/, "Acme file");
    await waitFor(() => expect(h.text()).toBe(yaml.replace("Acme document", "Acme file")));
    expect(h.text()).toContain("# main type");
    expect(h.text()).toContain("# one");
  });

  it("writes a protocol and a context menu entry; a refused scheme is explained", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "shortcuts");
    await userEvent.click(await screen.findByRole("button", { name: "Add a protocol" }));
    const p = await screen.findByRole("group", { name: "Protocol 1" });
    await fill(p, /^Scheme/, "https");
    expect(await screen.findByText(/are refused/)).toBeInTheDocument();
    await fill(await screen.findByRole("group", { name: "https://" }), /^Scheme/, "acme");
    await fill(await screen.findByRole("group", { name: "acme://" }), /^Program that handles the link/, "Acme.exe");
    await waitFor(() => expect(docOf(h.text()).get(["protocols"])).toEqual([{ scheme: "acme", program: "Acme.exe" }]));

    await userEvent.click(screen.getByRole("button", { name: "Add a menu entry" }));
    const c = await screen.findByRole("group", { name: "Menu entry 1" });
    await fill(c, /^Menu text/, "Open with Acme");
    const entry = await screen.findByRole("group", { name: "Open with Acme" });
    await fill(entry, /^Program to run/, "Acme.exe");
    await userEvent.click(within(entry).getByRole("checkbox", { name: "Folders" }));
    await waitFor(() => expect(docOf(h.text()).get(["contextMenu", 0, "on"])).toEqual(["allFiles", "folders"]));
    await userEvent.click(within(entry).getByRole("checkbox", { name: "Every file" }));
    await userEvent.click(within(entry).getByRole("checkbox", { name: "Folders" }));
    await waitFor(() => expect(docOf(h.text()).has(["contextMenu", 0, "on"])).toBe(false));
    expect(await within(entry).findByText(/Choose where the entry appears/)).toBeInTheDocument();
    await fill(entry, /^Only for these file types/, ".txt, .log");
    await waitFor(() => expect(docOf(h.text()).get(["contextMenu"])).toEqual([{ name: "Open with Acme", program: "Acme.exe", extensions: [".txt", ".log"] }]));
    await userEvent.click(screen.getByRole("button", { name: "Remove Open with Acme" }));
    await waitFor(() => expect(docOf(h.text()).has(["contextMenu"])).toBe(false));
  });
});

describe("Services screen: IIS and COM", () => {
  it("adds, edits and removes an IIS site with its bindings", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "iis");
    await userEvent.click(await screen.findByRole("button", { name: "Add a site" }));
    const card = await screen.findByRole("group", { name: "Site 1" });
    await fill(card, /^Site name/, "Acme");
    await fill(await screen.findByRole("group", { name: "Acme" }), /^Folder/, "web");
    await waitFor(() => expect(docOf(h.text()).get(["iis", "sites"])).toEqual([{ name: "Acme", path: "web", bindings: [{ protocol: "http", port: 80 }] }]));

    const site = await screen.findByRole("group", { name: "Acme" });
    const binding = await within(site).findByRole("group", { name: "http://*:80" });
    await fill(binding, /^Host name/, "acme.example.com");
    await waitFor(() => expect(docOf(h.text()).get(["iis", "sites", 0, "bindings", 0, "host"])).toBe("acme.example.com"));
    const b2 = await within(site).findByRole("group", { name: "http://acme.example.com:80" });
    await userEvent.selectOptions(within(b2).getByRole("combobox", { name: /^Protocol/ }), "https");
    await fill(await within(site).findByRole("group", { name: "https://acme.example.com:80" }), /^Port/, "8443");
    const b3 = await within(site).findByRole("group", { name: "https://acme.example.com:8443" });
    await fill(b3, /^Certificate thumbprint/, "[[CERT_THUMBPRINT]");
    await waitFor(() =>
      expect(docOf(h.text()).get(["iis", "sites", 0, "bindings", 0])).toEqual({ protocol: "https", port: 8443, host: "acme.example.com", certificate: "[CERT_THUMBPRINT]" }),
    );
    // A port that is neither a number nor a property is refused and not written.
    await fill(b3, /^Port/, "abc");
    expect(await within(b3).findByText(/Use a number from 1 to 65535/)).toBeInTheDocument();
    expect(docOf(h.text()).get(["iis", "sites", 0, "bindings", 0, "port"])).toBe(8443);
    await fill(b3, /^Port/, "[[HTTPS_PORT]");
    await waitFor(() => expect(docOf(h.text()).get(["iis", "sites", 0, "bindings", 0, "port"])).toBe("[HTTPS_PORT]"));

    await userEvent.click(screen.getByRole("button", { name: "Remove Acme" }));
    await waitFor(() => expect(docOf(h.text()).has(["iis"])).toBe(false));
    expect(await screen.findByText(/No new sites yet/)).toBeInTheDocument();
  });

  it("edits an application pool and an application; the password is a property name", async () => {
    const yaml = PROJECT("files: [a/]\niis:\n  # the pool\n  appPools:\n    - name: AcmePool   # main\n      identity: ACME\\svc\n  applications:\n    - site: Default Web Site\n      path: /acme\n      physicalPath: web\n");
    const h = await renderWithStub(yaml);
    await open(h, "iis", false);
    const pool = await screen.findByRole("group", { name: "AcmePool" });
    await fill(pool, /^Password property/, "POOL_PASSWORD");
    await waitFor(() => expect(docOf(h.text()).get(["iis", "appPools", 0, "password"])).toBe("[POOL_PASSWORD]"));
    expect(h.text()).toContain("# the pool");
    expect(h.text()).toContain("# main");
    await fill(pool, /^Password property/, "lower");
    expect(await within(pool).findByText(/Use capital letters/)).toBeInTheDocument();
    expect(docOf(h.text()).get(["iis", "appPools", 0, "password"])).toBe("[POOL_PASSWORD]");

    const app = await screen.findByRole("group", { name: "Default Web Site /acme" });
    await userEvent.selectOptions(within(app).getByRole("combobox", { name: /^Kind/ }), "virtualDirectory");
    await waitFor(() => expect(docOf(h.text()).get(["iis", "applications", 0, "type"])).toBe("virtualDirectory"));
    await userEvent.click(screen.getByRole("button", { name: "Remove Default Web Site /acme" }));
    await waitFor(() => expect(docOf(h.text()).has(["iis", "applications"])).toBe(false));
    expect(docOf(h.text()).get(["iis", "appPools", 0, "name"])).toBe("AcmePool");
  });

  it("adds a COM class with a generated GUID, edits it and removes it", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "com");
    await userEvent.click(await screen.findByRole("button", { name: "Add a COM class" }));
    const card = await screen.findByRole("group", { name: "COM class 1" });
    await userEvent.click(within(card).getByRole("button", { name: "Generate Class ID (CLSID)" }));
    await waitFor(() => expect(String(docOf(h.text()).get(["com", "classes", 0, "clsid"]))).toMatch(/^[0-9A-F]{8}(-[0-9A-F]{4}){3}-[0-9A-F]{12}$/));
    const clsid = String(docOf(h.text()).get(["com", "classes", 0, "clsid"]));
    const named = await screen.findByRole("group", { name: clsid });
    await fill(named, /^Server file/, "Widgets.dll");
    await fill(named, /^ProgId/, "Acme.Widget.1");
    await waitFor(() => expect(docOf(h.text()).get(["com", "classes"])).toEqual([{ clsid, file: "Widgets.dll", progId: "Acme.Widget.1" }]));

    // A .NET class shows its extra keys even though they are under Advanced.
    await act(async () => h.store.setAdvanced(false));
    const c2 = await screen.findByRole("group", { name: "Acme.Widget.1" });
    expect(within(c2).queryByRole("checkbox", { name: /A .NET class/ })).toBeNull();
    await act(async () => h.store.setAdvanced(true));
    autoExpandMore();
    await userEvent.click(await within(c2).findByRole("checkbox", { name: /A .NET class/ }));
    await waitFor(() => expect(docOf(h.text()).get(["com", "classes", 0, "dotnet"])).toBe(true));
    await fill(c2, /^Assembly name/, "Acme.Widgets, Version=1.0.0.0");
    await fill(c2, /^Type name/, "Acme.Widgets.Widget");
    await waitFor(() => expect(docOf(h.text()).get(["com", "classes", 0])).toMatchObject({ dotnet: true, assembly: "Acme.Widgets, Version=1.0.0.0", class: "Acme.Widgets.Widget" }));

    await fill(c2, /^Class ID/, "not a guid");
    expect(await within(c2).findByText(/Use a GUID such as/)).toBeInTheDocument();

    await userEvent.click(screen.getByRole("button", { name: "Remove Acme.Widget.1" }));
    await waitFor(() => expect(docOf(h.text()).has(["com"])).toBe(false));
  });

  it("adds a type library and an interface", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "com");
    await userEvent.click(await screen.findByRole("button", { name: "Add a type library" }));
    const lib = await screen.findByRole("group", { name: "Type library 1" });
    await userEvent.click(within(lib).getByRole("button", { name: "Generate Library ID (LIBID)" }));
    await fill(lib, /^File with the library/, "Widgets.tlb");
    await waitFor(() => expect(docOf(h.text()).get(["com", "typeLibs", 0])).toMatchObject({ file: "Widgets.tlb", version: "1.0" }));
    await userEvent.click(screen.getByRole("button", { name: "Add an interface" }));
    const ifc = await screen.findByRole("group", { name: "Interface 1" });
    await userEvent.click(within(ifc).getByRole("button", { name: "Generate Interface ID (IID)" }));
    await fill(ifc, /^Interface name/, "IWidget");
    const id = String(docOf(h.text()).get(["com", "typeLibs", 0, "id"]));
    const named = await screen.findByRole("group", { name: "IWidget" });
    const ref = await within(named).findByRole("combobox", { name: /^Type library ID/ });
    await userEvent.type(ref, id);
    await userEvent.tab();
    await waitFor(() => expect(docOf(h.text()).get(["com", "interfaces", 0])).toMatchObject({ name: "IWidget", typeLib: id }));
  });
});

describe("Build screen: checks after install (expect)", () => {
  it("adds a registry check, edits it, changes the steps and removes it", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "build");
    await userEvent.click(await screen.findByRole("button", { name: "Add a check" }));
    const card = await screen.findByRole("group", { name: "Check 1" });
    await userEvent.selectOptions(within(card).getByRole("combobox", { name: /^What to check/ }), "registry");
    await waitFor(() => expect(docOf(h.text()).get(["expect"])).toEqual([{ registry: "" }]));
    await fill(await screen.findByRole("group", { name: "Check 1" }), /^Registry key/, "HKLM\\Software\\Acme");
    const named = await screen.findByRole("group", { name: "registry: HKLM\\Software\\Acme" });
    await fill(named, /^Value name/, "InstallChannel");
    await fill(named, /^Value must equal/, "stable");
    await waitFor(() => expect(docOf(h.text()).get(["expect"])).toEqual([{ registry: "HKLM\\Software\\Acme", name: "InstallChannel", equals: "stable" }]));

    await userEvent.click(within(named).getByRole("checkbox", { name: "Upgrade" }));
    await waitFor(() => expect(docOf(h.text()).get(["expect", 0, "after"])).toEqual(["install", "upgrade"]));
    await userEvent.click(within(named).getByRole("checkbox", { name: "Upgrade" }));
    await waitFor(() => expect(docOf(h.text()).has(["expect", 0, "after"])).toBe(false));
    await userEvent.selectOptions(within(named).getByRole("combobox", { name: /^After uninstall/ }), "ignore");
    await waitFor(() => expect(docOf(h.text()).get(["expect", 0, "afterUninstall"])).toBe("ignore"));

    // Changing the kind starts again but keeps when the check runs.
    await userEvent.selectOptions(within(named).getByRole("combobox", { name: /^What to check/ }), "port");
    await waitFor(() => expect(docOf(h.text()).get(["expect"])).toEqual([{ port: 8080, afterUninstall: "ignore" }]));
    await fill(await screen.findByRole("group", { name: "port: 8080" }), /^Port/, "99999");
    expect(await screen.findByText("Use a whole number from 1 to 65535.")).toBeInTheDocument();
    expect(docOf(h.text()).get(["expect", 0, "port"])).toBe(8080);

    await userEvent.click(screen.getByRole("button", { name: "Remove port: 8080" }));
    await waitFor(() => expect(docOf(h.text()).has(["expect"])).toBe(false));
    expect(await screen.findByText(/No checks yet/)).toBeInTheDocument();
  });

  it("editing a check keeps comments, and a service check has its own fields", async () => {
    const yaml = PROJECT("files: [a/]\n# checks\nexpect:\n  # the service\n  - service: AcmeAgent   # svc\n    status: running\n");
    const h = await renderWithStub(yaml);
    await open(h, "build", false);
    const card = await screen.findByRole("group", { name: "service: AcmeAgent" });
    await userEvent.selectOptions(within(card).getByRole("combobox", { name: /^Start type/ }), "delayedAuto");
    await waitFor(() => expect(h.text()).toBe(yaml.replace("    status: running\n", "    status: running\n    start: delayedAuto\n")));
    expect(h.text()).toContain("# the service");
    expect(h.text()).toContain("# svc");
    await fill(card, /^Service name/, "AcmeAgent2");
    await waitFor(() => expect(docOf(h.text()).get(["expect", 0, "service"])).toBe("AcmeAgent2"));
    expect(h.text()).toContain("# svc");
  });
});

const FULL = PROJECT(`files: [a/]
fileAssociations:
  - extensions: [.acme, .acmex]
    description: Acme document
    program: Acme.exe
    verbs:
      - name: print
        label: "&Print"
protocols:
  - scheme: acme
    program: Acme.exe
contextMenu:
  - name: Open with Acme
    program: Acme.exe
    on: [allFiles, folders]
    extensions: .txt
iis:
  appPools:
    - name: AcmePool
      identity: ACME\\svc
      password: "[POOL_PASSWORD]"
      recycleAt: ["03:00"]
  sites:
    - name: Acme
      path: web
      appPool: AcmePool
      bindings:
        - { protocol: http, port: 80, host: acme.example.com }
        - { protocol: https, port: 443, certificate: "[CERT_THUMBPRINT]", requireSni: true }
  applications:
    - site: Default Web Site
      path: /acme
      physicalPath: web
com:
  typeLibs:
    - id: 1B2C3D4E-5F60-4718-8A9B-0C1D2E3F4A5B
      file: Widgets.tlb
      version: "1.0"
  classes:
    - clsid: 6C0F7A1E-3D52-4B8A-9E14-0A7B5C2D8F31
      file: Widgets.dll
      progId: Acme.Widget.1
      typeLib: 1B2C3D4E-5F60-4718-8A9B-0C1D2E3F4A5B
    - clsid: 7D1A8B2F-4E63-4C9B-AF25-1B8C6D3E9A42
      file: Acme.Widgets.dll
      dotnet: true
      assembly: Acme.Widgets
      class: Acme.Widgets.Widget
  interfaces:
    - iid: 2C3D4E5F-6071-4829-9BAC-1D2E3F4A5B6C
      name: IWidget
      typeLib: 1B2C3D4E-5F60-4718-8A9B-0C1D2E3F4A5B
expect:
  - file: Acme.Agent.exe
    minVersion: 1.4.0
  - registry: HKLM\\Software\\Acme
    name: InstallChannel
    equals: stable
  - service: AcmeAgent
    status: running
    after: [install, repair]
  - run: Acme.Agent.exe
    arguments: --version
    timeoutSeconds: 10
  - http: http://localhost:8080/health
    status: 200
  - port: 8080
  - shortcut: Acme Agent Console
    location: startMenu
  - environment: ACME_AGENT_HOME
    contains: "[INSTALLDIR]"
`);

describe("axe: populated Shortcuts, Services and Build screens", () => {
  for (const topic of ["shortcuts", "build"] as const) {
    it(`${topic} (English, advanced shown)`, async () => {
      const h = await renderWithStub(FULL);
      await open(h, topic);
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
    it(`${topic} (empty, advanced shown)`, async () => {
      const h = await renderWithStub(PROJECT("files: [a/]\n"));
      await open(h, topic);
      await screen.findAllByRole("heading", { level: 2 });
      expect(await axeViolations()).toEqual([]);
    });
  }
});
