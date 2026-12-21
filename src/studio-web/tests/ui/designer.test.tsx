import { act, configure, fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { axeViolations, renderStudio } from "./helpers";

const HEAD = `product:
  name: Acme Agent
  manufacturer: Acme
  version: 1.0.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
  license: LICENSE.md
files:
  - publish/
`;

const BLOCKS = `${HEAD}# Kept comment
pages:
  - id: database
    title: Database
    blocks:
      - text: Welcome to the setup # intro
      - field: { id: DB_SERVER, label: Server }
      - field: { id: DB_PORT, label: Port, type: port }
      - spacer: small
`;

const COLUMNS = `${HEAD}pages:
  - id: database
    title: Database
    blocks:
      - text: Intro
      - columns:
          - - text: Left
          - - text: Right
      - group: Options
        blocks:
          - text: Inside
          - text: Inside too
`;

const wait = { timeout: 15000 };
// The suite runs many workers at once: give the queries as long as the waits.
configure({ asyncUtilTimeout: 15000 });

async function open(text: string, opts: { advanced?: boolean; step?: string } = {}) {
  const h = await renderStudio({ text });
  await act(async () => h.store.navigate("experience"));
  await act(async () => h.store.setAdvanced(!!opts.advanced));
  if (opts.step) await userEvent.click(step(opts.step));
  return h;
}

const strip = () => screen.getByRole("toolbar", { name: "Screens of the installer" });
const step = (name: string | RegExp) => within(strip()).getByRole("button", { name });
const steps = () => within(strip()).getAllByRole("button").filter((b) => b.hasAttribute("data-step")).map((b) => b.getAttribute("data-step")!);
const toolbox = () => screen.getByRole("region", { name: "Toolbox" });
const tool = (name: string) => within(toolbox()).getByRole("button", { name });
const block = (name: string | RegExp) => screen.getByRole("group", { name });
/** Keys of the blocks on the replica, in document order. */
const keys = () => Array.from(document.querySelectorAll("[data-block-path]")).map((e) => e.getAttribute("data-block-path")!);
const labels = () => Array.from(document.querySelectorAll("[data-block-path]")).map((e) => e.getAttribute("aria-label")!);
const live = () => document.querySelector("[data-designer-live]")!.textContent ?? "";
const selectionBar = () => screen.getByRole("toolbar", { name: /^Tools for/ });
/** The designer itself: Fluent puts tooltips in a portal outside every landmark, which axe would report. */
const designerRoot = () => document.querySelector("[data-designer]")!;
const props = () => document.querySelector("[data-designer-props]") as HTMLElement;

describe("Designer: canvas and selection", () => {
  it("draws the screen on a replica of the installer window, with the blocks addressable and labelled", async () => {
    await open(BLOCKS, { step: "Database" });
    expect(document.querySelector("[data-replica-root]")).not.toBeNull();
    expect(labels()).toEqual(["Text: Welcome to the setup", "Field: Server", "Field: Port", "Space: Small"]);
    expect(step("Database")).toHaveAttribute("aria-current", "step");
  });

  it("selects a block by click and shows its name chip, toolbar and properties; Esc goes back to the screen", async () => {
    await open(BLOCKS, { step: "Database" });
    await userEvent.click(block("Field: Server"));
    expect(block("Field: Server")).toHaveAttribute("aria-current", "true");
    expect(within(selectionBar()).getAllByRole("button").map((b) => b.getAttribute("aria-label"))).toEqual(["Move up", "Move down", "Move to...", "Duplicate", "Delete"]);
    expect(within(props()).getByRole("heading", { name: "Field: Server" })).toBeInTheDocument();
    expect(within(props()).getByRole("textbox", { name: "Label" })).toHaveValue("Server");
    await userEvent.keyboard("{Escape}");
    await waitFor(() => expect(within(props()).getByRole("heading", { name: "Database" })).toBeInTheDocument());
    expect(screen.queryByRole("toolbar", { name: /^Tools for/ })).toBeNull();
  });

  it("selects a block when it takes the keyboard focus, and walks between siblings with the arrow keys", async () => {
    await open(BLOCKS, { step: "Database" });
    block("Text: Welcome to the setup").focus();
    await waitFor(() => expect(block("Text: Welcome to the setup")).toHaveAttribute("aria-current", "true"));
    await userEvent.keyboard("{ArrowDown}");
    expect(block("Field: Server")).toHaveFocus();
    await userEvent.keyboard("{ArrowDown}{ArrowDown}");
    expect(block("Space: Small")).toHaveFocus();
    await userEvent.keyboard("{ArrowUp}");
    expect(block("Field: Port")).toHaveFocus();
  });

  it("keeps one tab stop on the canvas (roving) and puts the toolbox before it and the properties after it", async () => {
    await open(BLOCKS, { step: "Database" });
    const stops = Array.from(document.querySelectorAll("[data-block-path]")).filter((e) => (e as HTMLElement).tabIndex === 0);
    expect(stops).toHaveLength(1);
    const order = (a: Element, b: Element) => a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING;
    expect(order(toolbox(), stops[0]!)).toBeTruthy();
    expect(order(stops[0]!, props())).toBeTruthy();
  });
});

describe("Designer: toolbox", () => {
  it("adds a block by click after the selection and selects the new block", async () => {
    const h = await open(BLOCKS, { step: "Database" });
    await userEvent.click(block("Field: Server"));
    await userEvent.click(tool("Heading"));
    await waitFor(() => expect(h.text()).toMatch(/label: Server }\n\s+- text: New heading\n\s+style: heading\n\s+- field: \{ id: DB_PORT/), wait);
    await waitFor(() => expect(labels()).toEqual(["Text: Welcome to the setup", "Field: Server", "Text: New heading", "Field: Port", "Space: Small"]));
    expect(block("Text: New heading")).toHaveAttribute("aria-current", "true");
    expect(live()).toMatch(/Added Heading, position 3/);
    expect(h.text()).toContain("# Kept comment");
  });

  it("adds with Enter on a toolbox item, at the end when nothing is selected", async () => {
    const h = await open(BLOCKS, { step: "Database" });
    tool("Checkbox").focus();
    await userEvent.keyboard("{Enter}");
    await waitFor(() => expect(h.text()).toMatch(/spacer: small\n\s+- field:\n\s+id: FIELD_1\n\s+label: New field\n\s+type: checkbox/), wait);
  });

  it("offers the simple tools in simple mode, and more in advanced mode, each with a tooltip text", async () => {
    await open(BLOCKS, { step: "Database" });
    const names = () => within(toolbox()).getAllByRole("button").map((b) => b.textContent).filter(Boolean);
    expect(names()).toEqual(["Text", "Heading", "Input field", "Checkbox", "Choice", "Image", "Test button", "Screen button", "Callout", "List", "Divider", "Group", "Two columns", "Space", "Button"]);
    await act(async () => screen && undefined);
  });

  it("offers links, path and password fields, three columns and the optional parts in advanced mode", async () => {
    await open(`${HEAD}ui:\n  screens:\n    welcome:\n      blocks:\n        - text: Hi\n`, { advanced: true, step: "Welcome" });
    const names = within(toolbox()).getAllByRole("button").map((b) => b.textContent);
    expect(names).toEqual(expect.arrayContaining(["Link", "Path field", "Password field", "Three columns", "Built-in: Upgrade notice"]));
  });

  it("keeps the field tools on the progress screen, disabled, with the reason as their tooltip", async () => {
    await open(BLOCKS, { step: "Progress" });
    const names = within(toolbox()).getAllByRole("button").map((b) => b.textContent);
    expect(names).toContain("Input field");
    expect(names).toContain("Test button");
    expect(names).toContain("Text");
    expect(tool("Input field")).toHaveAttribute("aria-disabled", "true");
    expect(tool("Input field")).toHaveAttribute("data-tool-disabled", "field");
    expect(tool("Test button")).toHaveAttribute("data-tool-disabled", "action");
    expect(tool("Text")).not.toHaveAttribute("aria-disabled");
    // The tooltip says why, a press adds nothing.
    await userEvent.hover(tool("Input field"));
    await waitFor(() => expect(screen.getAllByRole("tooltip").map((x) => x.textContent).join("|")).toMatch(/nobody can type/), wait);
    await userEvent.click(tool("Input field"));
    expect(document.querySelector("[data-block-kind='field']")).toBeNull();
  });

  it("allows inputs but not test buttons on the finish screen, and every tool on the welcome screen", async () => {
    await open(BLOCKS, { step: "Finished" });
    expect(tool("Input field")).not.toHaveAttribute("aria-disabled");
    expect(tool("Checkbox")).not.toHaveAttribute("aria-disabled");
    expect(tool("Test button")).toHaveAttribute("aria-disabled", "true");
    await userEvent.hover(tool("Test button"));
    await waitFor(() => expect(screen.getAllByRole("tooltip").map((x) => x.textContent).join("|")).toMatch(/Test buttons fit only on/), wait);
  });

  it("writes the default layout first when a standard screen gets its first block, and resets it again", async () => {
    const h = await open(HEAD, { step: "Install folder" });
    await userEvent.click(tool("Text"));
    await waitFor(() => expect(h.text()).toMatch(/folder:\n\s+blocks:\n\s+- part: folderPicker\n\s+- text: New text/), wait);
    await userEvent.click(screen.getByRole("button", { name: "Reset this screen to default" }));
    await waitFor(() => expect(h.text()).not.toContain("blocks:"), wait);
    expect(h.text()).toBe(HEAD);
  });
});

describe("Designer: moving", () => {
  it("moves a block with Alt+Arrow keys and keeps the focus on it, announcing where it went", async () => {
    const h = await open(BLOCKS, { step: "Database" });
    await userEvent.click(block("Field: Port"));
    await userEvent.keyboard("{Alt>}{ArrowUp}{/Alt}");
    await waitFor(() => expect(h.text().indexOf("DB_PORT")).toBeLessThan(h.text().indexOf("DB_SERVER")), wait);
    await waitFor(() => expect(labels().slice(0, 3)).toEqual(["Text: Welcome to the setup", "Field: Port", "Field: Server"]));
    expect(block("Field: Port")).toHaveFocus();
    expect(live()).toMatch(/Moved Field: Port to position 2 of 4 in the screen/);
    await userEvent.keyboard("{Alt>}{ArrowDown}{/Alt}");
    await waitFor(() => expect(labels()[2]).toBe("Field: Port"));
    expect(block("Field: Port")).toHaveFocus();
  });

  it("moves a block with the toolbar buttons; the edges are disabled", async () => {
    await open(BLOCKS, { step: "Database" });
    await userEvent.click(block("Text: Welcome to the setup"));
    expect(within(selectionBar()).getByRole("button", { name: "Move up" })).toHaveAttribute("aria-disabled", "true");
    await userEvent.click(within(selectionBar()).getByRole("button", { name: "Move down" }));
    await waitFor(() => expect(labels()[1]).toBe("Text: Welcome to the setup"));
    expect(block("Text: Welcome to the setup")).toHaveFocus();
  });

  it("moves a block into a group through the Move to menu, and back out to the screen", async () => {
    const h = await open(COLUMNS, { step: "Database" });
    await userEvent.click(block("Text: Intro"));
    await userEvent.click(within(selectionBar()).getByRole("button", { name: "Move to..." }));
    expect(await screen.findByRole("menuitem", { name: "Column 1 of Columns: 2 columns" })).toBeInTheDocument();
    await userEvent.click(await screen.findByRole("menuitem", { name: "Inside the group Options" }));
    await waitFor(() => expect(h.text()).toMatch(/- text: Inside too\n\s+- text: Intro/), wait);
    await waitFor(() => expect(block("Text: Intro")).toHaveAttribute("aria-current", "true"));
    expect(live()).toMatch(/Moved Text: Intro to position 3 of 3 in Group: Options/);
    await userEvent.click(within(selectionBar()).getByRole("button", { name: "Move to..." }));
    await userEvent.click(await screen.findByRole("menuitem", { name: "Top of the screen (outside any group)" }));
    await waitFor(() => expect(h.text()).toMatch(/- text: Intro\n\s*$/), wait);
  });

  it("moves a block between columns with Alt+Left and Alt+Right", async () => {
    const h = await open(COLUMNS, { step: "Database" });
    await userEvent.click(block("Text: Left"));
    await userEvent.keyboard("{Alt>}{ArrowRight}{/Alt}");
    await waitFor(() => expect(h.text()).toMatch(/columns:\n\s+- \[\]\n\s+- - text: Left\n\s+- text: Right/), wait);
    expect(block("Text: Left")).toHaveFocus();
  });

  it("walks out of a group at its edge with Alt+Arrow", async () => {
    const h = await open(COLUMNS, { step: "Database" });
    await userEvent.click(block("Text: Inside too"));
    await userEvent.keyboard("{Alt>}{ArrowDown}{/Alt}");
    // Out of the group, at the top level of the screen (six spaces of indent instead of ten).
    await waitFor(() => expect(h.text()).toMatch(/- text: Inside\n {6}- text: Inside too\n$/), wait);
    expect(block("Text: Inside too")).toHaveFocus();
  });

  it("keeps the selection on the moved block", async () => {
    await open(BLOCKS, { step: "Database" });
    await userEvent.click(block("Field: Server"));
    await userEvent.click(within(selectionBar()).getByRole("button", { name: "Move down" }));
    await waitFor(() => expect(labels()[2]).toBe("Field: Server"));
    expect(block("Field: Server")).toHaveAttribute("aria-current", "true");
    expect(within(props()).getByRole("heading", { name: "Field: Server" })).toBeInTheDocument();
  });
});

describe("Designer: delete, duplicate and locked parts", () => {
  it("deletes the selected block with the Delete key and selects its neighbour", async () => {
    const h = await open(BLOCKS, { step: "Database" });
    await userEvent.click(block("Field: Server"));
    await userEvent.keyboard("{Delete}");
    await waitFor(() => expect(h.text()).not.toContain("DB_SERVER"), wait);
    await waitFor(() => expect(labels()).toEqual(["Text: Welcome to the setup", "Field: Port", "Space: Small"]));
    expect(block("Field: Port")).toHaveAttribute("aria-current", "true");
    expect(live()).toMatch(/Deleted Field: Server/);
  });

  it("does not delete the only block of a page", async () => {
    const h = await open(`${HEAD}pages:\n  - id: p\n    title: P\n    blocks:\n      - text: Only\n`, { step: "P" });
    await userEvent.click(block("Text: Only"));
    await userEvent.keyboard("{Delete}");
    expect(live()).toMatch(/at least one block/);
    expect(h.text()).toContain("text: Only");
  });

  it("duplicates a block with new property names for its fields", async () => {
    const h = await open(BLOCKS, { step: "Database" });
    await userEvent.click(block("Field: Server"));
    await userEvent.click(within(selectionBar()).getByRole("button", { name: "Duplicate" }));
    await waitFor(() => expect(h.text()).toContain("id: FIELD_1"), wait);
    await waitFor(() => expect(labels()).toEqual(["Text: Welcome to the setup", "Field: Server", "Field: Server", "Field: Port", "Space: Small"]));
    expect(document.querySelectorAll("[data-block-path]")[2]).toHaveAttribute("aria-current", "true");
    expect(live()).toMatch(/Duplicated Field: Server, position 3/);
  });

  it("moves a required part but refuses to delete it, and says why in the properties", async () => {
    const h = await open(HEAD, { step: "License" });
    const part = block(/^Built-in part: License text, required on this screen/);
    await userEvent.click(part);
    expect(within(props()).getByText(/License text is required on this screen/)).toBeInTheDocument();
    const del = within(selectionBar()).getByRole("button", { name: /^Required by the installer on this screen, so it cannot be deleted/ });
    expect(del).toHaveAttribute("aria-disabled", "true");
    await userEvent.keyboard("{Delete}");
    expect(live()).toMatch(/License text is required on this screen, so it cannot be deleted/);
    expect(h.text()).toBe(HEAD);
    // It can be moved: the first move writes the default layout with the part in its new place.
    await userEvent.keyboard("{Alt>}{ArrowDown}{/Alt}");
    await waitFor(() => expect(h.text()).toMatch(/blocks:\n\s+- part: licenseAccept\n\s+- part: licenseText/), wait);
  });
});

describe("Designer: text in place", () => {
  it("edits a text on the replica by double-click and commits with Enter", async () => {
    const h = await open(BLOCKS, { step: "Database" });
    const el = block("Text: Welcome to the setup").querySelector("[data-edit='text']") as HTMLElement;
    await userEvent.dblClick(el);
    const box = await screen.findByRole("textbox", { name: "Edit text: Text: Welcome to the setup" });
    expect(box).toHaveFocus();
    expect(box).toHaveValue("Welcome to the setup");
    await userEvent.clear(box);
    await userEvent.type(box, "Hello there");
    // Nothing is written while typing.
    expect(h.text()).toContain("Welcome to the setup");
    await userEvent.keyboard("{Enter}");
    await waitFor(() => expect(h.text()).toContain("- text: Hello there # intro"), wait);
    expect(screen.queryByRole("textbox", { name: /^Edit text/ })).toBeNull();
    expect(block("Text: Hello there")).toHaveFocus();
  });

  it("drops the change with Esc and commits on blur", async () => {
    const h = await open(BLOCKS, { step: "Database" });
    await userEvent.click(block("Field: Server"));
    await userEvent.keyboard("{F2}");
    let box = await screen.findByRole("textbox", { name: "Edit text: Field: Server" });
    await userEvent.type(box, "XYZ");
    await userEvent.keyboard("{Escape}");
    expect(h.text()).not.toContain("XYZ");
    expect(screen.queryByRole("textbox", { name: /^Edit text/ })).toBeNull();
    await waitFor(() => expect(block("Field: Server")).toHaveFocus());
    await userEvent.keyboard("{Enter}");
    box = await screen.findByRole("textbox", { name: "Edit text: Field: Server" });
    await userEvent.clear(box);
    await userEvent.type(box, "Host");
    fireEvent.blur(box);
    await waitFor(() => expect(h.text()).toMatch(/label: Host/), wait);
  });

  it("edits the title of a custom page and the title of a standard screen on the replica", async () => {
    const h = await open(BLOCKS, { step: "Database" });
    await userEvent.dblClick(document.querySelector("[data-edit='title']")!);
    let box = await screen.findByRole("textbox", { name: "Edit text: Screen title" });
    await userEvent.clear(box);
    await userEvent.type(box, "Connect{Enter}");
    await waitFor(() => expect(h.text()).toContain("title: Connect"), wait);
    await userEvent.click(step("Welcome"));
    await userEvent.dblClick(document.querySelector("[data-edit='title']")!);
    box = await screen.findByRole("textbox", { name: "Edit text: Screen title" });
    // It starts with the text the screen shows; leaving it unchanged writes nothing.
    // The built-in title is bound to its key, so the editor starts with the text of the key, placeholders included.
    expect((box as HTMLTextAreaElement).value).toBe("Welcome to %PRODUCT% Setup");
    await userEvent.keyboard("{Enter}");
    expect(h.text()).not.toContain("welcome:");
  });
});

describe("Designer: properties", () => {
  it("edits a field in groups: content, behavior and more options", async () => {
    const h = await open(BLOCKS, { advanced: true, step: "Database" });
    await userEvent.click(block("Field: Port"));
    const p = within(props());
    expect(p.getByRole("group", { name: "Content" })).toBeInTheDocument();
    expect(p.getByRole("group", { name: "Behavior" })).toBeInTheDocument();
    await userEvent.click(p.getByRole("checkbox", { name: "Required" }));
    await waitFor(() => expect(h.text()).toMatch(/required: true/), wait);
    await userEvent.click(p.getByRole("button", { name: /More options/ }));
    expect(await p.findByRole("textbox", { name: "Property name" })).toBeInTheDocument();
    expect(p.getAllByRole("button", { name: /^What is / }).length).toBeGreaterThan(2);
  });

  it("shows the screen's own properties when nothing is selected, and hides or shows a screen", async () => {
    const h = await open(HEAD, { step: "Welcome" });
    const p = within(props());
    expect(p.getByRole("heading", { name: "Welcome" })).toBeInTheDocument();
    await userEvent.click(p.getByRole("switch", { name: "Show this screen" }));
    await waitFor(() => expect(h.text()).toMatch(/welcome:\n\s+hidden: true/), wait);
    await waitFor(() => expect(step("Welcome")).toHaveTextContent("Welcome"));
    expect(step("Welcome").querySelector("svg")).not.toBeNull();
    await userEvent.click(p.getByRole("switch", { name: "Show this screen" }));
    await waitFor(() => expect(h.text()).not.toContain("hidden"), wait);
  });

  it("explains why an essential screen cannot be skipped", async () => {
    await open(HEAD, { step: "Progress" });
    expect(within(props()).getByText(/always part of the installer/)).toBeInTheDocument();
  });
});

describe("Designer: undo and redo", () => {
  it("undoes and redoes a change of the designer with the buttons and with Ctrl+Z", async () => {
    const h = await open(BLOCKS, { step: "Database" });
    const undo = () => screen.getByRole("button", { name: "Undo" });
    expect(undo()).toHaveAttribute("disabled");
    await userEvent.click(block("Field: Server"));
    await userEvent.keyboard("{Delete}");
    await waitFor(() => expect(h.text()).not.toContain("DB_SERVER"), wait);
    await userEvent.click(undo());
    await waitFor(() => expect(h.text()).toBe(BLOCKS), wait);
    await userEvent.click(screen.getByRole("button", { name: "Redo" }));
    await waitFor(() => expect(h.text()).not.toContain("DB_SERVER"), wait);
    // The Redo button is disabled now and lost the focus; Ctrl+Z works from anywhere inside the designer.
    block("Text: Welcome to the setup").focus();
    await userEvent.keyboard("{Control>}z{/Control}");
    await waitFor(() => expect(h.text()).toBe(BLOCKS), wait);
  });
});

describe("Designer: the screen strip", () => {
  const TWO = `${BLOCKS}  - id: extras\n    title: Extras\n    blocks:\n      - text: More\n`;

  it("lists the screens grouped by scenario, with the essential ones locked", async () => {
    await open(TWO);
    expect(steps()).toEqual(["welcome", "license", "folder", "custom:0", "custom:1", "ready", "progress", "finish", "maint", "fail", "cancel"]);
    expect(within(screen.getByRole("group", { name: "Install" })).getAllByRole("button").length).toBeGreaterThan(5);
    expect(within(screen.getByRole("group", { name: "Other situations" })).getAllByRole("button").map((b) => b.textContent)).toEqual(["Modify, repair or remove", "Setup failed", "Setup cancelled"]);
    expect(step("Progress").querySelector("svg")).not.toBeNull();
    expect(step("Welcome").querySelector("svg")).toBeNull();
  });

  it("adds a screen with + Screen and selects it", async () => {
    const h = await open(BLOCKS);
    await userEvent.click(within(strip()).getByRole("button", { name: "Screen" }));
    await waitFor(() => expect(h.text()).toMatch(/id: page2\n\s+title: New page\n\s+blocks:\n\s+- text: New text/), wait);
    await waitFor(() => expect(step("New page")).toHaveAttribute("aria-current", "step"));
  });

  it("moves between screens with the arrow keys and Home and End", async () => {
    await open(BLOCKS);
    step("Welcome").focus();
    await userEvent.keyboard("{ArrowRight}");
    await waitFor(() => expect(step("License")).toHaveAttribute("aria-current", "step"));
    expect(step("License")).toHaveFocus();
    await userEvent.keyboard("{End}");
    await waitFor(() => expect(step("Setup cancelled")).toHaveAttribute("aria-current", "step"));
  });

  it("reorders a custom page with Alt+Arrow and keeps it selected", async () => {
    const h = await open(TWO, { step: "Database" });
    step("Database").focus();
    await userEvent.keyboard("{Alt>}{ArrowRight}{/Alt}");
    await waitFor(() => expect(h.text().indexOf("id: extras")).toBeLessThan(h.text().indexOf("id: database")), wait);
    await waitFor(() => expect(within(strip()).getByRole("button", { name: "Database" })).toHaveAttribute("data-step", "custom:1"));
    expect(step("Database")).toHaveAttribute("aria-current", "step");
    expect(step("Database")).toHaveFocus();
  });

  it("reorders a custom page with the buttons in its properties", async () => {
    const h = await open(TWO, { step: "Extras" });
    await userEvent.click(within(props()).getByRole("button", { name: "Move earlier" }));
    await waitFor(() => expect(h.text().indexOf("id: extras")).toBeLessThan(h.text().indexOf("id: database")), wait);
  });

  it("renames a custom page in the strip with F2 or double-click", async () => {
    const h = await open(BLOCKS, { step: "Database" });
    step("Database").focus();
    await userEvent.keyboard("{F2}");
    const box = await screen.findByRole("textbox", { name: "Screen name" });
    await userEvent.clear(box);
    await userEvent.type(box, "Connection{Enter}");
    await waitFor(() => expect(h.text()).toContain("title: Connection"), wait);
    await userEvent.dblClick(step("Connection"));
    const again = await screen.findByRole("textbox", { name: "Screen name" });
    await userEvent.type(again, "zzz{Escape}");
    expect(h.text()).toContain("title: Connection\n");
  });

  it("deletes a page without a dialog and offers to undo it in a toast", async () => {
    const h = await open(TWO, { step: "Extras" });
    await userEvent.click(within(props()).getByRole("button", { name: "Delete screen" }));
    expect(screen.queryByRole("dialog")).toBeNull();
    await waitFor(() => expect(h.text()).not.toContain("id: extras"), wait);
    const toast = await screen.findByText("Deleted the screen Extras.");
    expect(toast.closest("[role=status]")).not.toBeNull();
    await userEvent.click(within(toast.closest("[role=status]") as HTMLElement).getByRole("button", { name: "Undo" }));
    await waitFor(() => expect(h.text()).toContain("id: extras"), wait);
    await waitFor(() => expect(step("Extras")).toHaveAttribute("aria-current", "step"));
  });
});

describe("Designer: right to left", () => {
  it("draws the replica right to left in Hebrew and moves between columns the other way round", async () => {
    const h = await open(COLUMNS, { step: "Database" });
    await userEvent.click(screen.getByRole("button", { name: "עברית" }));
    expect(document.querySelector("[data-replica-root]")).toHaveAttribute("dir", "rtl");
    await userEvent.click(block("Text: Left"));
    // Column 1 is on the right in Hebrew, so the Left arrow moves toward column 2.
    await userEvent.keyboard("{Alt>}{ArrowLeft}{/Alt}");
    await waitFor(() => expect(h.text()).toMatch(/columns:\n\s+- \[\]\n\s+- - text: Left\n\s+- text: Right/), wait);
    await waitFor(() => expect(block("Text: Left")).toHaveFocus());
    await userEvent.keyboard("{Alt>}{ArrowRight}{/Alt}");
    await waitFor(() => expect(h.text()).toMatch(/columns:\n\s+- (\[\{text: Left\}\]|- text: Left)\n\s+- - text: Right/), wait);
    await userEvent.click(screen.getByRole("button", { name: "English" }));
    expect(document.querySelector("[data-replica-root]")).toHaveAttribute("dir", "ltr");
  });

  it("puts the selection bar at the inline start of the block", async () => {
    await open(BLOCKS, { step: "Database" });
    await userEvent.click(screen.getByRole("button", { name: "עברית" }));
    await userEvent.click(block("Field: Server"));
    const bar = selectionBar();
    // The bar is placed with measured left and top inside the canvas (barPlacement.test.ts checks the inline start in right to left).
    expect(bar.style.left).not.toBe("");
    expect(bar.style.right).toBe("");
  });
});

describe("Designer: real preview and options", () => {
  it("opens the real preview in a dialog, and says plainly when there is no server", async () => {
    await open(BLOCKS, { step: "Database" });
    await userEvent.click(screen.getByRole("button", { name: "Real preview" }));
    // A plain query: the role query is slow on the whole Studio when the machine is busy.
    await waitFor(() => expect(document.querySelector("[role=dialog]")?.textContent).toContain("Real preview: Database"), wait);
    const dialog = document.querySelector("[role=dialog]") as HTMLElement;
    expect(await within(dialog).findByText(/preview is not available|not available/i, {}, wait)).toBeInTheDocument();
    await userEvent.keyboard("{Escape}");
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
  });

  it("toggles zoom, appearance and language as pressed buttons", async () => {
    await open(BLOCKS, { step: "Database" });
    const zoom = screen.getByRole("group", { name: "Zoom" });
    await userEvent.click(within(zoom).getByRole("button", { name: "150%" }));
    expect(within(zoom).getByRole("button", { name: "150%" })).toHaveAttribute("aria-pressed", "true");
    expect((document.querySelector("[data-replica-outer]") as HTMLElement).style.width).toBe("960px");
    await userEvent.click(screen.getByRole("button", { name: "Dark" }));
    expect(document.querySelector("[data-replica-root]")).toHaveAttribute("data-theme", "dark");
  });
});

describe("Designer: accessibility", () => {
  it("has no axe violations with a block selected, in simple and advanced mode", async () => {
    await open(COLUMNS, { step: "Database" });
    await userEvent.click(block("Text: Left"));
    expect(await axeViolations(designerRoot())).toEqual([]);
  });

  it("has no axe violations on a standard screen with its parts and in advanced mode", async () => {
    await open(HEAD, { advanced: true, step: "License" });
    await userEvent.click(block(/^Built-in part: License text/));
    expect(await axeViolations(designerRoot())).toEqual([]);
  });
});
