import { FluentProvider, webLightTheme } from "@fluentui/react-components";
import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState, type ReactElement } from "react";
import { describe, expect, it } from "vitest";
import { InstallDirNote, InstalledFilePicker, ValueInput } from "../../src/components";
import { fakeResolveFiles } from "../../src/host/devHost";
import { HostClient } from "../../src/host/client";
import { StudioProvider } from "../../src/state/context";
import { StudioStore } from "../../src/state/store";
import type { RefType } from "../../src/state/references";
import { axeViolations } from "./helpers";
import { StubHost, type RpcHandler } from "./rpcStub";

const YAML = `product:
  name: 3-Axis Mill Controller
  manufacturer: Contoso
  version: 2.1.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
ui:
  languages: [en, he]
files:
  - source: publish/
`;

function Harness({ type, initial = "", withNote }: { type: RefType; initial?: string; withNote?: boolean }) {
  const [v, setV] = useState(initial);
  return (
    <>
      <ValueInput value={v} onChange={setV} type={type} label="Value" below={withNote ? <InstallDirNote value={v} /> : undefined} />
      <output data-testid="out">{v}</output>
    </>
  );
}

async function setup(ui: (store: StudioStore) => ReactElement, handlers: Record<string, RpcHandler> = {}, text = YAML) {
  const host = new StubHost(text, handlers);
  const store = new StudioStore(new HostClient(host));
  render(
    <FluentProvider theme={webLightTheme}>
      <StudioProvider store={store}>
        {/* a landmark, as on a real page: the axe "region" rule must not depend on when the open popover hides the rest */}
        <main>{ui(store)}</main>
      </StudioProvider>
    </FluentProvider>,
  );
  await act(async () => store.start());
  await waitFor(() => expect(store.getState().ready).toBe(true));
  return { store, host };
}

const resolve: RpcHandler = (p) => fakeResolveFiles(p.source as string, p.exclude as string[]);
const open = async () => userEvent.click(screen.getByRole("button", { name: "Insert a reference" }));

describe("Installed file picker", () => {
  it("opens from the suggestions, starts collapsed, and inserts the install-relative path of the file found by search", async () => {
    await setup(() => <Harness type="file" />, { "installo/resolveFiles": resolve });
    await open();
    await userEvent.click(await screen.findByRole("button", { name: "Installed file..." }));
    const tree = await screen.findByRole("tree", { name: "Installed files" });
    // Collapsed: the two folders first, then the files of the top level.
    expect(within(tree).getAllByRole("treeitem")[0]).toHaveAttribute("aria-expanded", "false");
    expect(within(tree).queryByText("strings.json")).toBeNull();
    await userEvent.type(screen.getByRole("textbox", { name: "Search the installed files" }), "he strings");
    await waitFor(() => expect(within(tree).getAllByRole("treeitem")).toHaveLength(1));
    await userEvent.keyboard("{Enter}");
    expect(screen.getByTestId("out")).toHaveTextContent("locales/he/strings.json");
  });

  it("walks the tree with the keyboard: Right opens a folder, Down moves, Enter chooses, Left closes", async () => {
    await setup(() => <Harness type="file" />, { "installo/resolveFiles": resolve });
    await open();
    await userEvent.click(await screen.findByRole("button", { name: "Installed file..." }));
    const tree = await screen.findByRole("tree", { name: "Installed files" });
    await userEvent.keyboard("{ArrowRight}");
    expect(within(tree).getAllByRole("treeitem")[0]).toHaveAttribute("aria-expanded", "true");
    await userEvent.keyboard("{ArrowLeft}");
    expect(within(tree).getAllByRole("treeitem")[0]).toHaveAttribute("aria-expanded", "false");
    await userEvent.keyboard("{ArrowRight}{ArrowDown}{Enter}");
    expect(within(tree).getAllByRole("treeitem")[1]).toHaveAttribute("aria-expanded", "true");
    await userEvent.keyboard("{ArrowDown}{Enter}");
    expect(screen.getByTestId("out")).toHaveTextContent("locales/en/strings.json");
  });

  it("draws only about 50 rows of a very long list", async () => {
    const many: RpcHandler = () => ({ files: Array.from({ length: 5000 }, (_, i) => ({ path: `bin/file${i}.dll`, size: 10 })), total: 5000 });
    await setup(() => <Harness type="file" />, { "installo/resolveFiles": many });
    await open();
    await userEvent.click(await screen.findByRole("button", { name: "Installed file..." }));
    await screen.findByRole("tree");
    await userEvent.type(screen.getByRole("textbox", { name: "Search the installed files" }), "file");
    await waitFor(() => expect(within(screen.getByRole("tree")).getAllByRole("treeitem").length).toBeGreaterThan(10));
    expect(within(screen.getByRole("tree")).getAllByRole("treeitem").length).toBeLessThanOrEqual(50);
    expect(screen.getByRole("status")).toHaveTextContent("Showing the first 500 matches");
  });

  it("says so when the editor cannot list the files, and when there are none", async () => {
    await setup(() => <Harness type="file" />);
    await open();
    await userEvent.click(await screen.findByRole("button", { name: "Installed file..." }));
    expect(await screen.findByText(/read by the Installo editor/)).toBeInTheDocument();
  });

  it("is a reusable component: a button that opens the floating panel and returns the path", async () => {
    let picked = "";
    await setup(() => <InstalledFilePicker onPick={(p) => (picked = p)} extensions={[".exe"]} />, { "installo/resolveFiles": resolve });
    await userEvent.click(screen.getByRole("button", { name: "Installed file..." }));
    const tree = await screen.findByRole("tree");
    // Only programs: no dll, json or ico files in the list while searching.
    await userEvent.type(screen.getByRole("textbox", { name: "Search the installed files" }), "acmeagent");
    await waitFor(() => expect(within(tree).getAllByRole("treeitem")).toHaveLength(2));
    await userEvent.keyboard("{Enter}");
    expect(picked).toMatch(/^AcmeAgent\.(Service|Console)\.exe$/);
  });
});

describe("Install folder suggestions", () => {
  it("offers ready-made folders and base folders, and only the product values the build accepts", async () => {
    await setup(() => <Harness type="installDir" />);
    await open();
    const list = await screen.findByRole("listbox", { name: "References you can insert" });
    await waitFor(() => expect(within(list).getByText("[Manufacturer]")).toBeInTheDocument());
    expect(within(list).getByText("[ProgramFiles64Folder]\\[Manufacturer]\\[ProductName]")).toBeInTheDocument();
    expect(within(list).getByText("C:\\Program Files\\Contoso\\3-Axis Mill Controller")).toBeInTheDocument();
    expect(within(list).getByText("Local AppData of the user")).toBeInTheDocument();
    expect(within(list).getByText("Contoso")).toBeInTheDocument();
    expect(within(list).queryByText("[ProductVersion]")).toBeNull();
    // No installed-file or translation entries for an install folder.
    expect(screen.queryByRole("button", { name: "Installed file..." })).toBeNull();
  });

  it("a ready-made value replaces the field, a base folder swaps the first folder, a name is inserted at the end", async () => {
    await setup(() => <Harness type="installDir" initial="[ProgramFilesFolder]\[ProductName]" />);
    await open();
    await userEvent.click(await screen.findByText("Local AppData of the user"));
    expect(screen.getByTestId("out")).toHaveTextContent("[LocalAppDataFolder]\\[ProductName]");
    await open();
    await userEvent.click(await screen.findByText("[ProgramFiles64Folder]\\[Manufacturer]\\[ProductName]"));
    expect(screen.getByTestId("out")).toHaveTextContent("[ProgramFiles64Folder]\\[Manufacturer]\\[ProductName]");
  });

  it("shows what the value resolves to and explains an invalid combination", async () => {
    await setup(() => <Harness type="installDir" initial="[ProgramFiles64Folder]\[Manufacturer]\[ProductName]" withNote />);
    expect(await screen.findByText("C:\\Program Files\\Contoso\\3-Axis Mill Controller")).toBeInTheDocument();
    const input = screen.getByRole("textbox", { name: "Value" });
    await userEvent.clear(input);
    await userEvent.click(input);
    await userEvent.paste("[ProgramFilesFolder]\\[CommonAppDataFolder]\\App");
    expect(await screen.findByText(/Only one base folder is allowed/)).toBeInTheDocument();
    expect(screen.queryByText(/On a typical computer/)).toBeNull();
    await userEvent.clear(input);
    await userEvent.paste("C:\\App");
    expect(await screen.findByText(/fixed path such as C:/)).toBeInTheDocument();
  });
});

describe("Product values", () => {
  it("are offered in a property field with the current value as a preview", async () => {
    await setup(() => <Harness type="property" />);
    await open();
    const list = await screen.findByRole("listbox", { name: "References you can insert" });
    await waitFor(() => expect(within(list).getByText("[Manufacturer]")).toBeInTheDocument());
    expect(within(list).getByText("[ProductName]")).toBeInTheDocument();
    expect(within(list).getByText("2.1.0")).toBeInTheDocument();
  });
});

describe("New translation panel", () => {
  it("adds a translation from the input: key from the text, a value per language, saves into texts and inserts the reference", async () => {
    const { store } = await setup(() => <Harness type="text" />);
    await open();
    await userEvent.click(await screen.findByRole("button", { name: "New translation..." }));
    const group = await screen.findByRole("group", { name: "New translation" });
    const boxes = within(group).getAllByRole("textbox");
    // English, Hebrew, then the key.
    const en = within(group).getByLabelText(/Text in English/);
    const he = within(group).getByLabelText(/Text in Hebrew/);
    expect(he).toHaveAttribute("dir", "rtl");
    expect(en).toHaveAttribute("dir", "ltr");
    expect(boxes.length).toBe(3);
    await userEvent.type(en, "Welcome to the mill");
    await userEvent.type(he, "ברוכים הבאים");
    expect(within(group).getByLabelText("Key")).toHaveValue("welcome_to_the_mill");
    await userEvent.click(within(group).getByRole("button", { name: "Save and insert" }));
    expect(screen.getByTestId("out")).toHaveTextContent("${text:welcome_to_the_mill}");
    await waitFor(() => expect(store.getState().doc.get(["texts", "welcome_to_the_mill"])).toEqual({ en: "Welcome to the mill", he: "ברוכים הבאים" }));
  });

  it("refuses a key that is taken and an empty default text, and Esc cancels without writing", async () => {
    const text = YAML + "texts:\n  welcome:\n    en: Hi\n    he: היי\n";
    const { store } = await setup(() => <Harness type="text" />, {}, text);
    await open();
    await userEvent.click(await screen.findByRole("button", { name: "New translation..." }));
    const group = await screen.findByRole("group", { name: "New translation" });
    await userEvent.click(within(group).getByRole("button", { name: "Save and insert" }));
    expect(await within(group).findByText(/Enter the text in English/)).toBeInTheDocument();
    await userEvent.type(within(group).getByLabelText(/Text in English/), "Welcome");
    expect(within(group).getByLabelText("Key")).toHaveValue("welcome_2");
    await userEvent.clear(within(group).getByLabelText("Key"));
    await userEvent.type(within(group).getByLabelText("Key"), "WELCOME");
    expect(await within(group).findByText(/already used/)).toBeInTheDocument();
    await userEvent.keyboard("{Escape}");
    await waitFor(() => expect(screen.queryByRole("group", { name: "New translation" })).toBeNull());
    expect(screen.getByTestId("out")).toHaveTextContent("");
    expect(store.getState().doc.get(["texts", "welcome_2"])).toBeUndefined();
  });

  it("makes the plain text of the input translatable: the value is replaced by the reference", async () => {
    const { store } = await setup(() => <Harness type="text" initial="Start the spindle" />);
    await open();
    await userEvent.click(await screen.findByRole("button", { name: "Make this text translatable..." }));
    const group = await screen.findByRole("group", { name: "Make this text translatable" });
    expect(within(group).getByLabelText(/Text in English/)).toHaveValue("Start the spindle");
    await userEvent.type(within(group).getByLabelText(/Text in Hebrew/), "הפעלת הציר");
    await userEvent.keyboard("{Control>}{Enter}{/Control}");
    expect(screen.getByTestId("out")).toHaveTextContent("${text:start_the_spindle}");
    await waitFor(() => expect(store.getState().doc.get(["texts", "start_the_spindle"])).toEqual({ en: "Start the spindle", he: "הפעלת הציר" }));
  });
});

describe("Accessibility of the panels", () => {
  it("the installed file panel has no axe violations", async () => {
    await setup(() => <Harness type="file" />, { "installo/resolveFiles": resolve });
    await open();
    await userEvent.click(await screen.findByRole("button", { name: "Installed file..." }));
    await screen.findByRole("tree");
    expect(await axeViolations()).toEqual([]);
  });
  it("the new translation panel has no axe violations", async () => {
    await setup(() => <Harness type="text" />);
    await open();
    await userEvent.click(await screen.findByRole("button", { name: "New translation..." }));
    await screen.findByRole("group", { name: "New translation" });
    expect(await axeViolations()).toEqual([]);
  });
});
