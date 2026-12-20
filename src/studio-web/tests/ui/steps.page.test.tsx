// The Install steps page: lanes, cards, galleries, the recipe, the mode switch, the Checks section of a field, and accessibility.
import { act, cleanup, configure, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { axeViolations } from "./helpers";
import { PROJECT, renderWithStub } from "./rpcStub";
import { renderStudio } from "./helpers";

configure({ asyncUtilTimeout: 15000 });
const T = 20000;
const docOf = (text: string) => new YamlDoc(text);
const js = (h: { text: () => string }) => docOf(h.text()).toJS() as Record<string, any>;

beforeEach(() => window.localStorage.clear());

type Harness = Awaited<ReturnType<typeof renderWithStub>>;
async function open(h: Harness) {
  await act(async () => h.store.navigatePage("steps"));
  await screen.findByRole("heading", { level: 2, name: "Install steps" }, { timeout: T });
}
const lane = (name: string) => screen.getByRole("region", { name });
const card = (name: string | RegExp, root: HTMLElement | Document = document) => within(root instanceof Document ? root.body : root).getAllByRole("group", { name })[0]!;

const PAGES = `files:
  - publish/
pages:
  - id: toolkit
    title: Toolkit
    blocks:
      - field: { id: TOOLKIT_PATH, label: Toolkit folder, type: path }
`;
const EXAMPLE = `${PAGES}steps:
  - id: copy-toolkit
    at: beforeFiles
    when: TOOLKIT_PATH
    copy: "[TOOLKIT_PATH]"
    to: "[INSTALLDIR]"
  - id: stop-mill
    at: beforeFiles
    on: [install, upgrade]
    closeApp: MillPM.exe
  - id: first-run
    at: end
    run: bin\\FirstRun.cmd
  - id: stop-service
    on: uninstall
    run: bin\\Stop.cmd
  - id: tidy
    at: end
    on: [install, uninstall]
    delete: "[INSTALLDIR]\\\\logs"
checks:
  - value: "[INSTALLDIR]"
    freeSpaceMb: 2048
    severity: warning
    message: Less than 2 GB free.
`;
const WITH_FIELD_CHECKS = EXAMPLE.replace("type: path }", "type: path, checks: [ { folderExists: true, message: Missing. }, { contains: [ 'bin\\\\Toolkit.exe' ], message: Not the toolkit. } ] }");

describe("Install steps page", () => {
  it("is in the navigation under What gets installed and has the lanes of the timeline, each with an empty state that teaches", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await act(async () => h.store.navigatePage("files"));
    await userEvent.click(await screen.findByRole("button", { name: "Install steps" }));
    expect(h.store.getState().page).toBe("steps");
    for (const name of ["Before setup starts", "Before the files are copied", "Your files are copied", "After the files are copied", "At the end", "On uninstall"]) {
      expect(lane(name)).toBeInTheDocument();
    }
    expect(within(lane("Before setup starts")).getByText(/Checks stop a wrong choice before setup changes anything/)).toBeInTheDocument();
    expect(within(lane("Before the files are copied")).getByText(/closing the running program/)).toBeInTheDocument();
    expect(within(lane("After the files are copied")).getByText(/needs your files in place/)).toBeInTheDocument();
    expect(within(lane("At the end")).getByText(/Runs after everything else/)).toBeInTheDocument();
    expect(within(lane("On uninstall")).getByText(/removed by itself/)).toBeInTheDocument();
    expect(within(lane("Your files are copied")).getByText(/One file rule puts the product's files into the install folder/)).toBeInTheDocument();
  });

  it("shows each step and check as one plain sentence, in the lane of its stage", async () => {
    const h = await renderWithStub(PROJECT(EXAMPLE));
    await open(h);
    const before = lane("Before the files are copied");
    expect(within(before).getByText(/Copies everything from the folder the user chose \(TOOLKIT_PATH\) into the install folder\. Removed when the product is removed\./)).toBeInTheDocument();
    expect(within(before).getByText(/Asks MillPM\.exe to close, and stops it after 10 seconds\./)).toBeInTheDocument();
    expect(within(lane("At the end")).getByText(/Runs bin\\FirstRun\.cmd\./)).toBeInTheDocument();
    expect(within(lane("On uninstall")).getByText(/Runs bin\\Stop\.cmd\./)).toBeInTheDocument();
    expect(within(lane("Before setup starts")).getByText(/Checks that the drive of the install folder has at least 2 GB free\. Only warns; people can continue\./)).toBeInTheDocument();
    expect(within(lane("On uninstall")).getByText(/Also runs on removal/)).toBeInTheDocument();
  });

  it("the mode switch dims what does not run and says what happens to what was made earlier", async () => {
    const h = await renderWithStub(PROJECT(EXAMPLE));
    await open(h);
    await userEvent.click(screen.getByRole("radio", { name: "Upgrade" }));
    expect(screen.getByText(/An older version is replaced/)).toBeInTheDocument();
    const copy = document.querySelector('[data-card-key="step:0"]') as HTMLElement;
    expect(copy).toHaveAttribute("data-dimmed");
    expect(within(copy).getByText(/Not repeated on upgrade\. What it made earlier stays/)).toBeInTheDocument();
    const stop = document.querySelector('[data-card-key="step:1"]') as HTMLElement;
    expect(stop).not.toHaveAttribute("data-dimmed");
    expect(document.querySelector('[data-card-key="step:2"]')).toHaveAttribute("data-dimmed");
    await userEvent.click(screen.getByRole("radio", { name: "Uninstall" }));
    expect(within(copy).getByText(/Does not run on removal\. What it made is removed automatically\./)).toBeInTheDocument();
    expect(document.querySelector('[data-card-key="step:3"]')).not.toHaveAttribute("data-dimmed");
    expect(within(lane("On uninstall")).getByText("Removed automatically")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("radio", { name: "New install" }));
    expect(document.querySelector('[data-card-key="step:3"]')).toHaveAttribute("data-dimmed");
  });

  it("dims the checks of a page that an upgrade does not show", async () => {
    const h = await renderWithStub(PROJECT(WITH_FIELD_CHECKS.replace("    title: Toolkit", "    title: Toolkit\n    flow: install")));
    await open(h);
    await userEvent.click(screen.getByRole("radio", { name: "Upgrade" }));
    const group = within(lane("Before setup starts")).getByRole("group", { name: "Field Toolkit folder" });
    expect(group.querySelector("[data-dimmed]")).not.toBeNull();
    expect(within(group).getAllByText(/Skipped on upgrade: its page is not shown then\./).length).toBeGreaterThan(0);
  });

  it("adds a step from the gallery into the lane, pre-filled and open, and writes the contract YAML", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h);
    await userEvent.click(within(lane("Before the files are copied")).getByRole("button", { name: "Add a step" }));
    const gallery = await screen.findByRole("dialog", { name: "What should the step do?", hidden: true });
    await within(gallery).findByRole("button", { name: /^Copy files and folders/, hidden: true });
    for (const kind of ["Copy files and folders", "Create a folder", "Delete files", "Write a text file", "Run a program or script", "Close a running program"]) {
      expect(within(gallery).getByRole("button", { name: new RegExp(`^${kind}`), hidden: true })).toBeInTheDocument();
    }
    await userEvent.click(within(gallery).getByRole("button", { name: /^Create a folder/, hidden: true }));
    await waitFor(() => expect(js(h).steps).toEqual([{ id: "create-folder", at: "beforeFiles", createFolder: "[INSTALLDIR]\\data" }]), { timeout: T });
    const c = await screen.findByRole("group", { name: "Create a folder" });
    expect(within(c).getByRole("textbox", { name: "Folder to create" })).toHaveValue("[INSTALLDIR]\\data");
    expect(within(c).getByRole("combobox", { name: "When it happens" })).toHaveValue("beforeFiles");
    expect(within(lane("Before the files are copied")).queryByText(/closing the running program/)).not.toBeInTheDocument();

    await userEvent.click(within(lane("On uninstall")).getByRole("button", { name: "Add a step" }));
    await userEvent.click(within(await screen.findByRole("dialog", { name: "What should the step do?", hidden: true })).getByRole("button", { name: /^Close a running program/, hidden: true }));
    await waitFor(() => expect(js(h).steps[1]).toEqual({ id: "close-app", on: "uninstall", closeApp: "" }), { timeout: T });
  });

  it("edits a copy step with friendly controls: folders, include and exclude tokens, overwrite and what happens on removal", async () => {
    const h = await renderWithStub(PROJECT(EXAMPLE));
    await open(h);
    await userEvent.click(within(lane("Before the files are copied")).getByRole("button", { name: /^Copy files and folders/ }));
    const c = card("Copy files and folders", lane("Before the files are copied"));
    const include = within(c).getByRole("textbox", { name: "Only these files" });
    await userEvent.type(include, "*.dll{Enter}");
    await userEvent.type(include, "*.json");
    await userEvent.click(within(c).getByRole("button", { name: "Add to Only these files" }));
    await userEvent.type(within(c).getByRole("textbox", { name: "Skip these" }), "*.pdb{Enter}");
    await waitFor(() => expect(js(h).steps[0]).toMatchObject({ include: ["*.dll", "*.json"], exclude: ["*.pdb"] }), { timeout: T });
    await userEvent.selectOptions(within(c).getByRole("combobox", { name: "Files that already exist" }), "Replace only older ones");
    await userEvent.selectOptions(within(c).getByRole("combobox", { name: "When setup is removed" }), "Keep it");
    await waitFor(() => expect(js(h).steps[0]).toMatchObject({ overwrite: "newer", onUninstall: "keep" }), { timeout: T });
    expect(within(c).getByText(/Only \*\.dll and \*\.json\. Skips \*\.pdb\. Replaces only older files\. Stays when the product is removed\./)).toBeInTheDocument();
    await userEvent.click(within(c).getByRole("button", { name: "Remove *.pdb" }));
    await waitFor(() => expect(js(h).steps[0].exclude).toBeUndefined(), { timeout: T });
    // Back to the defaults takes the keys out.
    await userEvent.selectOptions(within(c).getByRole("combobox", { name: "Files that already exist" }), "Replace them");
    await waitFor(() => expect(js(h).steps[0].overwrite).toBeUndefined(), { timeout: T });
  });

  it("moves a step to another lane with When it happens, and sets the modes it runs in", async () => {
    const h = await renderWithStub(PROJECT(EXAMPLE));
    await open(h);
    const c = card("Run a program or script", lane("At the end"));
    await userEvent.click(within(c).getByRole("button", { name: /^Run a program or script/ }));
    await userEvent.selectOptions(within(c).getByRole("combobox", { name: "When it happens" }), "After the files are copied");
    await waitFor(() => expect(js(h).steps[2].at).toBeUndefined(), { timeout: T });
    expect(within(lane("After the files are copied")).getByText(/Runs bin\\FirstRun\.cmd\./)).toBeInTheDocument();
    const moved = card("Run a program or script", lane("After the files are copied"));
    await userEvent.click(within(moved).getByRole("checkbox", { name: "Upgrade" }));
    await waitFor(() => expect(js(h).steps[2].on).toEqual(["install", "upgrade"]), { timeout: T });
    await userEvent.selectOptions(within(moved).getByRole("combobox", { name: "When it happens" }), "When setup is removed");
    await waitFor(() => expect(js(h).steps[2].on).toBe("uninstall"), { timeout: T });
    expect(within(lane("On uninstall")).getAllByText(/Runs bin\\FirstRun\.cmd\./).length).toBeGreaterThan(0);
  });

  it("reorders inside a lane, duplicates with a new id and deletes, and the key goes with the last step", async () => {
    const h = await renderWithStub(PROJECT(`steps:\n  - { id: a, at: end, run: one.cmd }\n  - { id: b, at: end, run: two.cmd }\n`));
    await open(h);
    const ids = () => (js(h).steps as { id: string }[] | undefined)?.map((s) => s.id);
    const first = card("Run a program or script", lane("At the end"));
    await userEvent.click(within(first).getByRole("button", { name: /More actions for Run a program or script/ }));
    await userEvent.click(await screen.findByRole("menuitem", { name: /Move Run a program or script down/ }));
    await waitFor(() => expect(ids()).toEqual(["b", "a"]), { timeout: T });
    const top = within(lane("At the end")).getAllByRole("group", { name: "Run a program or script" })[0]!;
    await userEvent.click(within(top).getByRole("button", { name: /More actions for/ }));
    await userEvent.click(await screen.findByRole("menuitem", { name: /Duplicate/ }));
    await waitFor(() => expect(ids()).toEqual(["b", "b-2", "a"]), { timeout: T });
    for (let n = 0; n < 3; n++) {
      await userEvent.click(within(lane("At the end")).getAllByRole("button", { name: "Delete Run a program or script" })[0]!);
    }
    await waitFor(() => expect(js(h).steps).toBeUndefined(), { timeout: T });
    expect(h.text()).not.toContain("steps:");
  });

  it("shows hints for obvious mistakes: no target, a duplicate id, a folder check on a field that is not a path", async () => {
    const h = await renderWithStub(
      PROJECT(`pages:
  - id: p
    title: P
    blocks:
      - field: { id: NAME, label: Name, type: text, checks: [ { folderExists: true, message: Bad. } ] }
steps:
  - { id: same, copy: "[NAME]", to: "" }
  - { id: same, createFolder: "[INSTALLDIR]\\\\x" }
`),
    );
    await open(h);
    const copy = card("Copy files and folders");
    expect(within(copy).getByText(/Needs attention: Choose where to copy to\./)).toBeInTheDocument();
    await userEvent.click(within(copy).getByRole("button", { name: /^Copy files and folders/ }));
    expect(within(copy).getAllByText(/The id same is used more than once\./).length).toBeGreaterThan(0);
    const check = card("Folder exists");
    expect(within(check).getByText(/Needs attention: This check is for a folder, but the value is not a folder/)).toBeInTheDocument();
  });

  it("warns when a general check asks whether a folder field is a file, and turns it into Folder contains", async () => {
    const h = await renderWithStub(PROJECT(`${PAGES}checks:\n  - { value: "[TOOLKIT_PATH]", on: toolkit, fileExists: true, message: No file. }\n`));
    await open(h);
    const c = card("File exists");
    await userEvent.click(within(c).getByRole("button", { name: /^File exists/ }));
    expect(within(c).getByText(/"Toolkit folder" holds a folder, so this check asks whether the chosen path itself is a file/)).toBeInTheDocument();
    await userEvent.click(within(c).getByRole("button", { name: "Require a file inside the folder" }));
    await waitFor(() => expect(js(h).checks[0]).toMatchObject({ value: "[TOOLKIT_PATH]", on: "toolkit", contains: [] }), { timeout: T });
    expect(js(h).checks[0].fileExists).toBeUndefined();
  });

  it("keeps the step id behind Advanced, made from the kind, and can add one to a step that has none", async () => {
    const h = await renderWithStub(PROJECT("steps:\n  - { run: x.cmd }\n"));
    await open(h);
    const c = card("Run a program or script");
    await userEvent.click(within(c).getByRole("button", { name: /^Run a program or script/ }));
    expect(within(c).queryByRole("textbox", { name: "Step id" })).not.toBeInTheDocument();
    await userEvent.click(within(c).getByRole("button", { name: "Add an id" }));
    await waitFor(() => expect(js(h).steps[0].id).toBe("run"), { timeout: T });
    await userEvent.click(within(c).getByRole("button", { name: "Advanced" }));
    expect(within(c).getByRole("textbox", { name: "Step id" })).toHaveValue("run");
    expect(within(c).getByRole("combobox", { name: "If it fails" })).toBeInTheDocument();
    expect(within(c).getByRole("checkbox", { name: "Run as the signed in person" })).toBeInTheDocument();
  });

  it("adds a check of a kind from the gallery and edits it: value, screen, severity, message", async () => {
    const h = await renderWithStub(PROJECT(PAGES));
    await open(h);
    await userEvent.click(within(lane("Before setup starts")).getByRole("button", { name: "Add a check" }));
    const gallery = await screen.findByRole("dialog", { name: "What should the check make sure?", hidden: true });
    expect(within(gallery).getAllByRole("button", { hidden: true })).toHaveLength(13);
    await userEvent.click(within(gallery).getByRole("button", { name: /^Enough free space/, hidden: true }));
    await waitFor(() => expect(js(h).checks).toEqual([{ value: "[INSTALLDIR]", freeSpaceMb: 1000, message: "There is not enough free disk space." }]), { timeout: T });
    const c = await screen.findByRole("group", { name: "Enough free space" });
    await userEvent.selectOptions(within(c).getByRole("combobox", { name: "If it fails" }), "Warns only");
    const mb = within(c).getByRole("textbox", { name: /At least this much free/ });
    await userEvent.clear(mb);
    await userEvent.type(mb, "2000");
    await userEvent.tab();
    await userEvent.type(within(c).getByRole("textbox", { name: "Message when it fails" }), " Free some space.");
    await userEvent.tab();
    await waitFor(() => expect(js(h).checks[0]).toMatchObject({ freeSpaceMb: 2000, severity: "warning", message: "There is not enough free disk space. Free some space." }), { timeout: T });
    await userEvent.selectOptions(within(c).getByRole("combobox", { name: "Checked when Next is clicked on" }), "Toolkit");
    await waitFor(() => expect(js(h).checks[0].on).toBe("toolkit"), { timeout: T });
    // The group follows the page the check waits for.
    expect(within(lane("Before setup starts")).getByRole("group", { name: "When Next is clicked on Toolkit" })).toBeInTheDocument();
  });

  it("a script check picks an asset", async () => {
    const h = await renderWithStub(PROJECT("assets:\n  Probe: scripts/probe.ps1\n  Logo: assets/logo.png\nchecks:\n  - { value: '[INSTALLDIR]', script: '', message: Failed. }\n"));
    await open(h);
    const c = card("A script says it is fine");
    await userEvent.click(within(c).getByRole("button", { name: /^A script says it is fine/ }));
    await userEvent.click(within(c).getAllByRole("button", { name: "Insert a reference" })[1]!);
    const list = await screen.findByRole("listbox");
    const names = within(list).getAllByRole("option").map((o) => o.textContent);
    expect(names.filter((n) => /Probe/.test(n ?? ""))).toHaveLength(1);
    expect(names.some((n) => /Logo/.test(n ?? ""))).toBe(false);
    await userEvent.click(within(list).getByRole("option", { name: /Probe/ }));
    await waitFor(() => expect(js(h).checks[0].script).toBe("${asset:Probe}"), { timeout: T });
  });
});

describe("The recipe: copy a folder the user chose", () => {
  it("adds a new page for a new install with the path field, its checks and the copy step, as one undoable edit", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h);
    await userEvent.click(screen.getByRole("button", { name: "Copy a folder the user chose" }));
    const panel = await screen.findByRole("group", { name: "Copy a folder the user chose" });
    // No path field yet: the panel starts with a new question.
    expect(within(panel).getByRole("combobox", { name: "Folder question" })).toHaveValue("~new");
    const label = within(panel).getByRole("textbox", { name: /Question the person sees/ });
    await userEvent.clear(label);
    await userEvent.type(label, "Toolkit folder");
    expect(within(panel).getByRole("textbox", { name: /Name of the answer/ })).toHaveValue("TOOLKIT_FOLDER");
    await userEvent.type(within(panel).getByRole("textbox", { name: "The folder must contain" }), "bin\\Toolkit.exe{Enter}");
    await userEvent.type(within(panel).getByRole("textbox", { name: "The folder must contain" }), "config\\*.json{Enter}");
    const before = h.text();
    await userEvent.click(within(panel).getByRole("button", { name: "Add to the project" }));
    await waitFor(() => expect(js(h).steps).toBeDefined(), { timeout: T });
    const out = js(h);
    expect(out.pages).toEqual([
      {
        id: "page1",
        title: "Choose a folder",
        flow: "install",
        blocks: [
          {
            field: {
              id: "TOOLKIT_FOLDER",
              type: "path",
              label: "Toolkit folder",
              required: true,
              checks: [
                { folderExists: true, message: "This folder does not exist." },
                { contains: ["bin\\Toolkit.exe", "config\\*.json"], message: "This is not the right folder." },
              ],
            },
          },
        ],
      },
    ]);
    expect(out.steps).toEqual([{ id: "copy-folder", at: "beforeFiles", when: "TOOLKIT_FOLDER", status: "Copying files...", copy: "[TOOLKIT_FOLDER]", to: "[INSTALLDIR]" }]);
    expect(h.text()).not.toBe(before);
    // The page shows the three things and the panel closes.
    expect(await within(lane("Before the files are copied")).findByText(/Copies everything from the folder the user chose \(TOOLKIT_FOLDER\) into the install folder\./)).toBeInTheDocument();
    expect(within(lane("Before setup starts")).getByRole("group", { name: "Field Toolkit folder" })).toBeInTheDocument();
    expect(screen.queryByRole("group", { name: "Copy a folder the user chose" })).not.toBeInTheDocument();
  });

  it("uses an existing path field and refuses a taken or bad name of a new one", async () => {
    const h = await renderWithStub(PROJECT(PAGES));
    await open(h);
    await userEvent.click(screen.getByRole("button", { name: "Copy a folder the user chose" }));
    const panel = await screen.findByRole("group", { name: "Copy a folder the user chose" });
    expect(within(panel).getByRole("combobox", { name: "Folder question" })).toHaveValue("TOOLKIT_PATH");
    await userEvent.click(within(panel).getByRole("button", { name: "Add to the project" }));
    await waitFor(() => expect(js(h).steps).toBeDefined(), { timeout: T });
    expect(js(h).pages[0].blocks[0].field.checks).toEqual([{ folderExists: true, message: "This folder does not exist." }]);
    expect(js(h).steps[0]).toMatchObject({ id: "copy-folder", copy: "[TOOLKIT_PATH]", when: "TOOLKIT_PATH" });

    await userEvent.click(screen.getByRole("button", { name: "Copy a folder the user chose" }));
    const again = await screen.findByRole("group", { name: "Copy a folder the user chose" });
    await userEvent.selectOptions(within(again).getByRole("combobox", { name: "Folder question" }), "Ask a new question");
    const name = within(again).getByRole("textbox", { name: /Name of the answer/ });
    await userEvent.clear(name);
    await userEvent.type(name, "TOOLKIT_PATH");
    expect(await within(again).findByText("This name is already used.")).toBeInTheDocument();
    expect(within(again).getByRole("button", { name: "Add to the project" })).toBeDisabled();
  });
});

describe("Hebrew and right to left", () => {
  it("shows the page in Hebrew with the lanes and a sentence", async () => {
    const h = await renderWithStub(PROJECT(EXAMPLE));
    await act(async () => {
      h.store.setLocale("he");
      h.store.navigatePage("steps");
    });
    await screen.findByRole("heading", { level: 2, name: "שלבי ההתקנה" }, { timeout: T });
    expect(document.documentElement.dir).toBe("rtl");
    expect(screen.getByRole("region", { name: "לפני העתקת הקבצים" })).toBeInTheDocument();
    expect(screen.getByRole("region", { name: "בהסרה" })).toBeInTheDocument();
    expect(screen.getByRole("radio", { name: "שדרוג" })).toBeInTheDocument();
    expect(screen.getAllByText(/מעתיק את כל התוכן של/).length).toBeGreaterThan(0);
  });
});

describe("The Checks section of a field in the designer", () => {
  const PAGE = `product:\n  name: 3-Axis Mill Controller\n  manufacturer: Contoso\n  version: 1.0.0\n  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93\nfiles:\n  - publish/\n${PAGES.replace("files:\n  - publish/\n", "")}`;
  async function selectField(text: string) {
    const h = await renderStudio({ text });
    await act(async () => h.store.navigate("experience"));
    await act(async () => h.store.setAdvanced(true));
    const strip = screen.getByRole("toolbar", { name: "Screens of the installer" });
    await userEvent.click(within(strip).getByRole("button", { name: "Toolkit" }));
    await userEvent.click(await screen.findByRole("group", { name: "Field: Toolkit folder" }));
    return h;
  }

  it("adds a check where the field is, offering the kinds of a folder first, and writes the checks of the field", async () => {
    const h = await selectField(PAGE);
    const props = document.querySelector("[data-designer-props]") as HTMLElement;
    const section = within(props).getByRole("group", { name: "Checks" });
    expect(within(section).getByText(/Nothing is checked yet/)).toBeInTheDocument();
    await userEvent.click(within(section).getByRole("button", { name: "Add a check" }));
    const gallery = await screen.findByRole("dialog", { name: "What should the check make sure?", hidden: true });
    expect(within(gallery).getAllByRole("button", { hidden: true })[0]).toHaveTextContent("Folder exists");
    await userEvent.click(within(gallery).getByRole("button", { name: /^Folder contains/, hidden: true }));
    await waitFor(() => expect(js(h).pages[0].blocks[0].field.checks).toEqual([{ contains: [], message: "This folder does not hold what setup needs." }]), { timeout: T });
    const c = await within(props).findByRole("group", { name: "Folder contains" });
    await userEvent.type(within(c).getByRole("textbox", { name: "Files or folders" }), "bin\\Toolkit.exe{Enter}");
    await waitFor(() => expect(js(h).pages[0].blocks[0].field.checks[0].contains).toEqual(["bin\\Toolkit.exe"]), { timeout: T });
    expect(within(within(props).getByRole("group", { name: "Checks" })).getByRole("heading", { name: "Checks (1)" })).toBeInTheDocument();
    expect(within(c).getByText(/Checks that the folder chosen in ".+" contains bin\\Toolkit\.exe\./)).toBeInTheDocument();
    // Typed without Enter or Add: leaving the field still adds it (it used to be lost and the list stayed empty).
    await userEvent.type(within(c).getByRole("textbox", { name: "Files or folders" }), "LaunchPadVersionInfo\\LaunchPadVersionInfo.xml");
    await userEvent.click(document.body);
    await waitFor(() => expect(js(h).pages[0].blocks[0].field.checks[0].contains).toEqual(["bin\\Toolkit.exe", "LaunchPadVersionInfo\\LaunchPadVersionInfo.xml"]), { timeout: T });
    expect(within(c).getByRole("textbox", { name: "Files or folders" })).toHaveValue("");
    await userEvent.click(within(c).getByRole("button", { name: "Delete Folder contains" }));
    await waitFor(() => expect(js(h).pages[0].blocks[0].field.checks).toBeUndefined(), { timeout: T });
  });
});

describe("axe: the Install steps page", () => {
  it("empty, populated, with every card open, in English and in Hebrew", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h);
    expect(await axeViolations()).toEqual([]);

    cleanup();
    const full = await renderWithStub(PROJECT(WITH_FIELD_CHECKS));
    await open(full);
    expect(await axeViolations()).toEqual([]);
    for (const b of screen.getAllByRole("button", { name: /^(Copy files|Close a running|Run a program|Folder exists|Folder contains|Enough free)/ })) {
      if (b.getAttribute("aria-expanded") === "false") await userEvent.click(b);
    }
    expect(await axeViolations()).toEqual([]);
    await userEvent.click(within(lane("After the files are copied")).getByRole("button", { name: "Add a step" }));
    await screen.findByRole("dialog", { name: "What should the step do?", hidden: true });
    expect(await axeViolations()).toEqual([]);
  });

  it("Hebrew, right to left", async () => {
    const h = await renderWithStub(PROJECT(WITH_FIELD_CHECKS));
    await act(async () => {
      h.store.setLocale("he");
      h.store.navigatePage("steps");
    });
    await screen.findByRole("heading", { level: 2, name: "שלבי ההתקנה" }, { timeout: T });
    expect(await axeViolations()).toEqual([]);
    await userEvent.click(screen.getAllByRole("button", { name: /^העתקת קבצים ותיקיות/ })[0]!);
    expect(await axeViolations()).toEqual([]);
  });
});
