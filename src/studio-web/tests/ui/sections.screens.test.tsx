import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it } from "vitest";
import type { PageId } from "../../src/doc/nav";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { autoExpandMore, axeViolations } from "./helpers";
import { PROJECT, renderWithStub } from "./rpcStub";

const SYSTEM_PAGES = ["iis", "com", "sql", "instances", "misc"];
const docOf = (text: string) => new YamlDoc(text);
const T = 20000;

beforeEach(() => window.localStorage.clear());

/** Types into the field with the label, then leaves it so the edit is committed. */
async function fill(card: HTMLElement, label: string | RegExp, value: string) {
  const box = await within(card).findByRole("textbox", { name: label }, { timeout: T });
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
const findGroup = (name: string | RegExp) => screen.findByRole("group", { name }, { timeout: T });

describe("Behavior screen: SQL scripts", () => {
  it("adds, edits and removes a connection and a script", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "sql");
    await userEvent.click(await screen.findByRole("button", { name: "Add a connection" }, { timeout: T }));
    const card = await findGroup("Connection 1");
    await fill(card, /^Connection id/, "main");
    const named = await findGroup("main");
    // "[[" types one "[" (user-event reads a single "[" as a key name).
    await fill(named, /^Server/, "[[DB_SERVER]");
    await fill(named, /^Database/, "AcmeDb");
    await waitFor(() => expect(docOf(h.text()).get(["sql", "connections"])).toEqual([{ id: "main", server: "[DB_SERVER]", database: "AcmeDb" }]), { timeout: T });

    // SQL login: the two properties are names, never values.
    await userEvent.selectOptions(within(named).getByRole("combobox", { name: /^Sign in with/ }), "sql");
    await fill(named, /^Property that holds the login name/, "DB_USER");
    await fill(named, /^Property that holds the password/, "DB_PASSWORD");
    await waitFor(() => expect(docOf(h.text()).get(["sql", "connections", 0])).toEqual({ id: "main", server: "[DB_SERVER]", database: "AcmeDb", auth: "sql", userProperty: "DB_USER", passwordProperty: "DB_PASSWORD" }), { timeout: T });
    await userEvent.click(within(named).getByRole("checkbox", { name: /^Create the database/ }));
    await waitFor(() => expect(docOf(h.text()).get(["sql", "connections", 0, "createDatabase"])).toBe(true), { timeout: T });

    // A script uses the declared connection.
    await userEvent.click(screen.getByRole("button", { name: "Add a SQL script" }));
    const script = await findGroup("SQL script 1");
    expect(within(script).getByRole("combobox", { name: /^Connection/ })).toHaveValue("main");
    await fill(script, /^Script file/, "sql/001-schema.sql");
    await userEvent.click(within(script).getByRole("checkbox", { name: "Uninstalling" }));
    await userEvent.click(within(script).getByRole("checkbox", { name: /^Go on after an error/ }));
    await waitFor(() => expect(docOf(h.text()).get(["sql", "scripts"])).toEqual([{ connection: "main", file: "sql/001-schema.sql", when: ["install", "uninstall"], continueOnError: true }]), { timeout: T });

    // An installed script keeps its position when the source kind changes.
    await userEvent.selectOptions(within(await findGroup("sql/001-schema.sql")).getByRole("combobox", { name: /^Where the script comes from/ }), "installedFile");
    await waitFor(() => expect(docOf(h.text()).get(["sql", "scripts", 0, "installedFile"])).toBe("sql/001-schema.sql"), { timeout: T });
    expect(docOf(h.text()).has(["sql", "scripts", 0, "file"])).toBe(false);

    await userEvent.click(screen.getByRole("button", { name: "Remove sql/001-schema.sql" }));
    await waitFor(() => expect(docOf(h.text()).has(["sql", "scripts"])).toBe(false), { timeout: T });
    await userEvent.click(screen.getByRole("button", { name: "Remove main" }));
    await waitFor(() => expect(docOf(h.text()).has(["sql"])).toBe(false), { timeout: T });
  });

  it("the login and password properties take names only, and a literal in the file is not shown", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "sql");
    await userEvent.click(await screen.findByRole("button", { name: "Add a connection" }, { timeout: T }));
    const card = await findGroup("Connection 1");
    await userEvent.selectOptions(within(card).getByRole("combobox", { name: /^Sign in with/ }), "sql");
    await fill(card, /^Property that holds the password/, "hunter2!");
    expect(await within(card).findByText(/Use a property name/, undefined, { timeout: T })).toBeInTheDocument();
    expect(docOf(h.text()).has(["sql", "connections", 0, "passwordProperty"])).toBe(false);
    expect(h.text()).not.toContain("hunter2");
  });

  it("a literal password already in the file is neither shown nor kept", async () => {
    const yaml = PROJECT("files: [a/]\nsql:\n  connections:\n    - id: main\n      server: db\n      database: d\n      auth: sql\n      userProperty: DB_USER\n      passwordProperty: S3cret-Pass\n");
    const h = await renderWithStub(yaml);
    await open(h, "sql", false);
    const card = await findGroup("main");
    const box = within(card).getByRole("textbox", { name: /^Property that holds the password/ });
    expect(box).toHaveValue("");
    expect(await within(card).findByText(/holds a value, not a property name/, undefined, { timeout: T })).toBeInTheDocument();
    expect(document.body.textContent).not.toContain("S3cret-Pass");
    await fill(card, /^Property that holds the password/, "DB_PASSWORD");
    await waitFor(() => expect(docOf(h.text()).get(["sql", "connections", 0, "passwordProperty"])).toBe("DB_PASSWORD"), { timeout: T });
    expect(h.text()).not.toContain("S3cret-Pass");
  });

  it("keeps comments when a script is edited", async () => {
    const yaml = PROJECT("files: [a/]\n# database\nsql:\n  connections:\n    # main one\n    - id: main   # id\n      server: db\n      database: d\n  scripts:\n    - connection: main\n      file: a.sql\n");
    const h = await renderWithStub(yaml);
    await open(h, "sql", false);
    await fill(await findGroup("a.sql"), /^Script file/, "b.sql");
    await waitFor(() => expect(h.text()).toBe(yaml.replace("a.sql", "b.sql")), { timeout: T });
  });
});

describe("Behavior screen: instances", () => {
  it("adds, edits and removes an instance", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "instances");
    await fill(document.body, /^Instance property/, "INSTANCEID");
    await userEvent.click(await screen.findByRole("button", { name: "Add an instance" }, { timeout: T }));
    const card = await findGroup("Instance 1");
    await fill(card, /^Instance id/, "Test");
    const named = await findGroup("Test");
    await fill(named, /^Product name of the instance/, "Acme Test");
    await waitFor(() => expect(docOf(h.text()).get(["instances"])).toEqual({ property: "INSTANCEID", list: [{ id: "Test", productName: "Acme Test" }] }), { timeout: T });
    expect(await within(named).findByText(/MSINEWINSTANCE=1 TRANSFORMS=:Test\.mst/, undefined, { timeout: T })).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Remove Test" }));
    await waitFor(() => expect(docOf(h.text()).has(["instances", "list"])).toBe(false), { timeout: T });
  });
});

describe("Files screen: merge modules", () => {
  it("adds, edits and removes a merge module", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "files");
    await userEvent.click(await screen.findByRole("button", { name: "Add a merge module" }, { timeout: T }));
    await fill(await findGroup("Merge module 1"), /^Module file/, "modules/Acme_Runtime_x64.msm");
    const named = await findGroup("modules/Acme_Runtime_x64.msm");
    await fill(named, /^Feature/, "Reporting");
    await fill(named, /^Folder of the module/, "shared\\lib");
    await fill(named, /^Language id/, "1033");
    await waitFor(() => expect(docOf(h.text()).get(["mergeModules"])).toEqual([{ file: "modules/Acme_Runtime_x64.msm", feature: "Reporting", directory: "shared\\lib", language: 1033 }]), { timeout: T });
    await userEvent.click(screen.getByRole("button", { name: "Remove modules/Acme_Runtime_x64.msm" }));
    await waitFor(() => expect(docOf(h.text()).has(["mergeModules"])).toBe(false), { timeout: T });
  });

  it("is collapsed until Advanced is on or there are entries", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "files", false);
    await screen.findAllByRole("heading", { level: 2 }, { timeout: T });
    expect(screen.queryByRole("button", { name: "Add a merge module" })).toBeNull();
    const h2 = await renderWithStub(PROJECT("files: [a/]\nmergeModules:\n  - file: m.msm\n"));
    await open(h2, "files", false);
    expect(await findGroup("m.msm")).toBeInTheDocument();
  });
});

describe("Behavior screen: ETW manifests and counters", () => {
  it("adds, edits and removes an ETW manifest and a counter manifest", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "misc");
    await userEvent.click(await screen.findByRole("button", { name: "Add an ETW manifest" }, { timeout: T }));
    await fill(await findGroup("ETW manifest 1"), /^Manifest file/, "Acme.Events.man");
    const named = await findGroup("Acme.Events.man");
    await fill(named, /^Resource DLL/, "Acme.Events.dll");
    await userEvent.click(within(named).getByRole("checkbox", { name: /Also unregister/ }));
    await waitFor(() => expect(docOf(h.text()).get(["instrumentation", "etwManifests"])).toEqual([{ manifest: "Acme.Events.man", resourceFile: "Acme.Events.dll", duringUpgrade: true }]), { timeout: T });

    await userEvent.click(screen.getByRole("button", { name: "Add a counter manifest" }));
    await fill(await findGroup("Counter manifest 1"), /^Manifest file/, "Acme.Counters.man");
    await waitFor(() => expect(docOf(h.text()).get(["instrumentation", "perfCounters"])).toEqual([{ manifest: "Acme.Counters.man" }]), { timeout: T });

    await userEvent.click(screen.getByRole("button", { name: "Remove Acme.Events.man" }));
    await waitFor(() => expect(docOf(h.text()).has(["instrumentation", "etwManifests"])).toBe(false), { timeout: T });
    expect(docOf(h.text()).get(["instrumentation", "perfCounters"])).toEqual([{ manifest: "Acme.Counters.man" }]);
  });
});

describe("Build screen: ADMX, MSIX and the guide PDF", () => {
  it("adds an enum policy with choices; whole numbers are written as numbers", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "build");
    await userEvent.click(await screen.findByRole("button", { name: "Add a policy" }, { timeout: T }));
    await fill(await findGroup("Policy 1"), /^Policy id/, "Mode");
    const named = await findGroup("Mode");
    await fill(named, /^Registry value name/, "Mode");
    await userEvent.selectOptions(within(named).getByRole("combobox", { name: /^Kind of setting/ }), "enum");
    await userEvent.selectOptions(within(named).getByRole("combobox", { name: /^Applies to/ }), "both");
    await userEvent.click(await within(named).findByRole("button", { name: "Add a choice" }, { timeout: T }));
    const c1 = await findGroup("Choice 1");
    await fill(c1, /^Text in the list/, "Fast");
    await fill(await findGroup("Fast"), /^Value written/, "1");
    await userEvent.click(within(named).getByRole("button", { name: "Add a choice" }));
    await fill(await findGroup("Choice 2"), /^Text in the list/, "Slow");
    await fill(await findGroup("Slow"), /^Value written/, "slow");
    await waitFor(
      () =>
        expect(docOf(h.text()).get(["outputs", "admx", "policies"])).toEqual([
          { name: "Mode", registry: "both", value: "Mode", type: "enum", items: [{ name: "Fast", value: 1 }, { name: "Slow", value: "slow" }] },
        ]),
      { timeout: T },
    );
    await userEvent.click(screen.getByRole("button", { name: "Remove Slow" }));
    await waitFor(() => expect(docOf(h.text()).get(["outputs", "admx", "policies", 0, "items"])).toEqual([{ name: "Fast", value: 1 }]), { timeout: T });
    await userEvent.click(screen.getByRole("button", { name: "Remove Mode" }));
    await waitFor(() => expect(docOf(h.text()).has(["outputs", "admx"])).toBe(false), { timeout: T });
  });

  it("a number policy has a range, and the section keeps comments", async () => {
    const yaml = PROJECT("files: [a/]\n# outputs\noutputs:\n  admx:\n    category: Acme   # cat\n    policies:\n      - name: MaxItems   # one\n        registry: HKCU\n        value: MaxItems\n        type: number\n");
    const h = await renderWithStub(yaml);
    await open(h, "build", false);
    const card = await findGroup("MaxItems");
    await fill(card, /^Smallest number/, "1");
    await fill(card, /^Largest number/, "50");
    await waitFor(() => expect(docOf(h.text()).get(["outputs", "admx", "policies", 0])).toMatchObject({ min: 1, max: 50 }), { timeout: T });
    expect(h.text()).toContain("# outputs");
    expect(h.text()).toContain("# cat");
    expect(h.text()).toContain("# one");
    await fill(card, /^Smallest number/, "60");
    expect(await within(card).findByText(/larger than the largest/, undefined, { timeout: T })).toBeInTheDocument();
  });

  it("sets the MSIX publisher and keeps comments", async () => {
    const yaml = PROJECT("files: [a/]\n# outputs\noutputs:\n  intune: true   # keep\n");
    const h = await renderWithStub(yaml);
    await open(h, "build");
    await userEvent.click(await screen.findByRole("switch", { name: /^MSIX package/ }, { timeout: T }));
    await waitFor(() => expect(docOf(h.text()).get(["outputs", "msix"])).toBe(true), { timeout: T });
    await userEvent.click(await screen.findByRole("button", { name: "Set the publisher and details" }, { timeout: T }));
    await waitFor(() => expect(docOf(h.text()).get(["outputs", "msix"])).toEqual({ publisher: "CN=B" }), { timeout: T });
    const box = await screen.findByRole("textbox", { name: /^Publisher(?! name)/ }, { timeout: T });
    await userEvent.clear(box);
    await userEvent.type(box, "CN=Acme Ltd, O=Acme Ltd, C=US");
    await userEvent.tab();
    await waitFor(() => expect(docOf(h.text()).get(["outputs", "msix", "publisher"])).toBe("CN=Acme Ltd, O=Acme Ltd, C=US"), { timeout: T });
    const caps = await screen.findByRole("textbox", { name: /^Capabilities/ }, { timeout: T });
    await userEvent.type(caps, "internetClient");
    await userEvent.tab();
    await waitFor(() => expect(docOf(h.text()).get(["outputs", "msix", "capabilities"])).toEqual(["internetClient"]), { timeout: T });
    expect(h.text()).toContain("# outputs");
    expect(h.text()).toContain("# keep");
    await userEvent.click(screen.getByRole("button", { name: "Use the defaults" }));
    await waitFor(() => expect(docOf(h.text()).get(["outputs", "msix"])).toBe(true), { timeout: T });
    expect(h.text()).toContain("# keep");
    await userEvent.click(screen.getByRole("switch", { name: /^MSIX package/ }));
    await waitFor(() => expect(docOf(h.text()).has(["outputs", "msix"])).toBe(false), { timeout: T });
    expect(docOf(h.text()).get(["outputs", "intune"])).toBe(true);
  });

  it("writes the guide as a PDF too", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h, "build");
    await userEvent.click(await screen.findByRole("checkbox", { name: /^Also write the guide as a PDF/ }, { timeout: T }));
    await waitFor(() => expect(docOf(h.text()).get(["outputs", "guide"])).toEqual({ pdf: true }), { timeout: T });
    await userEvent.click(screen.getByRole("checkbox", { name: /^Also write the guide as a PDF/ }));
    await waitFor(() => expect(docOf(h.text()).has(["outputs"])).toBe(false), { timeout: T });
  });
});

const FULL = PROJECT(`files: [a/]
mergeModules:
  - file: modules/Acme_Runtime_x64.msm
    feature: Main
    directory: shared\\lib
    language: 1033
instrumentation:
  etwManifests:
    - manifest: Acme.Events.man
      resourceFile: Acme.Events.dll
  perfCounters:
    - manifest: Acme.Counters.man
instances:
  property: INSTANCEID
  list:
    - id: Test
      productName: Acme Test
sql:
  connections:
    - id: main
      server: "[DB_SERVER]"
      database: AcmeDb
      auth: sql
      userProperty: DB_USER
      passwordProperty: DB_PASSWORD
  scripts:
    - connection: main
      file: sql/001-schema.sql
      when: [install, repair]
outputs:
  guide:
    pdf: true
  msix:
    publisher: CN=Acme Ltd
    capabilities: [internetClient]
  admx:
    category: Acme
    policies:
      - name: Mode
        registry: HKLM
        value: Mode
        type: enum
        items:
          - name: Fast
            value: 1
          - name: Slow
            value: slow
      - name: MaxItems
        registry: both
        value: MaxItems
        type: number
        min: 1
        max: 50
`);

describe("axe: Behavior, Files, Services and Build with the new sections", () => {
  for (const topic of ["files", "build"] as const) {
    it(`${topic} (English, populated)`, async () => {
      const h = await renderWithStub(FULL);
      await open(h, topic);
      await screen.findAllByRole("heading", { level: 2 }, { timeout: T });
      expect(await axeViolations()).toEqual([]);
    }, 60000);
    it(`${topic} (Hebrew, right to left)`, async () => {
      const h = await renderWithStub(FULL);
      await act(async () => {
        h.store.setLocale("he");
        h.store.navigate(topic);
        h.store.setAdvanced(true);
      });
      await screen.findAllByRole("heading", { level: 2 }, { timeout: T });
      expect(document.documentElement.dir).toBe("rtl");
      expect(await axeViolations()).toEqual([]);
    }, 60000);
    it(`${topic} (empty, advanced shown)`, async () => {
      const h = await renderWithStub(PROJECT("files: [a/]\n"));
      await open(h, topic);
      await screen.findAllByRole("heading", { level: 2 }, { timeout: T });
      expect(await axeViolations()).toEqual([]);
    }, 60000);
  }
});
