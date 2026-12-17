// The friendly condition builder in the designer: it replaces the raw `when` text box of fields, blocks, pages, buttons and the launch check box.
import { act, configure, fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { renderStudio } from "./helpers";

const HEAD = `product:
  name: Acme Agent
  manufacturer: Acme
  version: 1.0.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
  license: LICENSE.md
files:
  - publish/
`;
const PAGES = `${HEAD}pages:
  - id: database
    title: Database
    blocks:
      - field: { id: SHOW_NOTES, label: Show notes, type: checkbox }
      - field: { id: DB_AUTH, label: Login, type: choice, options: [SQL, Windows] }
      - field: { id: DB_PORT, label: Port, type: port }
      - field: { id: NOTES, label: Notes }
`;
configure({ asyncUtilTimeout: 15000 });
const wait = { timeout: 15000 };
const strip = () => screen.getByRole("toolbar", { name: "Screens of the installer" });
const props = () => document.querySelector("[data-designer-props]") as HTMLElement;
const doc = (h: { text: () => string }, path: (string | number)[]) => new YamlDoc(h.text()).get(path);

async function open(text: string, step: string) {
  const h = await renderStudio({ text });
  await act(async () => h.store.navigate("experience"));
  await act(async () => h.store.setAdvanced(true));
  await userEvent.click(within(strip()).getByRole("button", { name: step }));
  return h;
}
/** Selects a field of the page and opens its "More options". */
async function selectField(h: Awaited<ReturnType<typeof open>>, name: string) {
  await userEvent.click(screen.getByRole("group", { name: `Field: ${name}` }));
  const more = within(props()).queryByRole("button", { name: /More options/ });
  if (more && more.getAttribute("aria-expanded") !== "true") await userEvent.click(more);
  return h;
}
const builder = () => within(props()).getByRole("group", { name: "Show only when (condition)" });
const row = (n: number) => within(builder()).getByRole("group", { name: `Condition ${n}` });
const NOTES_WHEN = ["pages", 0, "blocks", 3, "field", "when"];

describe("Condition builder", () => {
  it("starts as Always, adds an 'is ticked' row and writes the MSI text", async () => {
    const h = await open(PAGES, "Database");
    await selectField(h, "Notes");
    expect(within(builder()).getByText("Always")).toBeInTheDocument();
    await userEvent.click(within(builder()).getByRole("button", { name: "Add a condition" }));
    await userEvent.selectOptions(within(row(1)).getByRole("combobox", { name: "Field" }), "SHOW_NOTES");
    // The row has nothing more to ask for a check box: it reads "is ticked".
    await waitFor(() => expect(h.text()).toContain('when: SHOW_NOTES = "1"'), wait);
    expect(within(row(1)).getByRole("combobox", { name: "Comparison" })).toHaveValue("ticked");
    await userEvent.selectOptions(within(row(1)).getByRole("combobox", { name: "Comparison" }), "is not ticked");
    await waitFor(() => expect(doc(h, NOTES_WHEN)).toBe('SHOW_NOTES <> "1"'), wait);
  });

  it("offers the options of a choice field, joins rows with AND or OR and lists the built-in properties", async () => {
    const h = await open(PAGES, "Database");
    await selectField(h, "Notes");
    await userEvent.click(within(builder()).getByRole("button", { name: "Add a condition" }));
    await userEvent.selectOptions(within(row(1)).getByRole("combobox", { name: "Field" }), "DB_AUTH");
    // A choice with no option chosen is not written yet.
    expect(h.text()).not.toContain("when:");
    await userEvent.selectOptions(within(row(1)).getByRole("combobox", { name: "Value" }), "Windows");
    await waitFor(() => expect(doc(h, NOTES_WHEN)).toBe('DB_AUTH = "Windows"'), wait);
    await userEvent.click(within(builder()).getByRole("button", { name: "Add another condition" }));
    expect(within(row(2)).getByRole("option", { name: "The product is already installed" })).toBeInTheDocument();
    expect(within(row(2)).getByRole("option", { name: "Setup mode" })).toBeInTheDocument();
    await userEvent.selectOptions(within(row(2)).getByRole("combobox", { name: "Field" }), "The product is already installed");
    await userEvent.selectOptions(within(row(2)).getByRole("combobox", { name: "Comparison" }), "No");
    await waitFor(() => expect(doc(h, NOTES_WHEN)).toBe('DB_AUTH = "Windows" AND NOT Installed'), wait);
    await userEvent.selectOptions(within(builder()).getByRole("combobox", { name: "Match" }), "Any of these");
    await waitFor(() => expect(doc(h, NOTES_WHEN)).toBe('DB_AUTH = "Windows" OR NOT Installed'), wait);
  });

  it("offers number comparisons for a port, and writes the number as a number", async () => {
    const h = await open(PAGES, "Database");
    await selectField(h, "Notes");
    await userEvent.click(within(builder()).getByRole("button", { name: "Add a condition" }));
    await userEvent.selectOptions(within(row(1)).getByRole("combobox", { name: "Field" }), "DB_PORT");
    await userEvent.selectOptions(within(row(1)).getByRole("combobox", { name: "Comparison" }), "is at least");
    await userEvent.type(within(row(1)).getByRole("textbox", { name: "Value" }), "1024");
    await waitFor(() => expect(doc(h, NOTES_WHEN)).toBe("DB_PORT >= 1024"), wait);
  });

  it("refuses a value with a double quote and says so", async () => {
    const h = await open(PAGES, "Database");
    await selectField(h, "Notes");
    await userEvent.click(within(builder()).getByRole("button", { name: "Add a condition" }));
    await userEvent.selectOptions(within(row(1)).getByRole("combobox", { name: "Field" }), "NOTES");
    await userEvent.type(within(row(1)).getByRole("textbox", { name: "Value" }), 'a"b');
    expect(await within(row(1)).findByText("A value cannot contain a double quote.")).toBeInTheDocument();
    // The last text that could be written stays; the one with the quote is not written.
    expect(doc(h, NOTES_WHEN)).toBe('NOTES = "a"');
  });

  it("shows an existing simple condition as rows, with a missing field as its raw id and a warning", async () => {
    const h = await open(PAGES.replace("{ id: NOTES, label: Notes }", '{ id: NOTES, label: Notes, when: \'SHOW_NOTES = "1" or GONE <> "x"\' }'), "Database");
    await selectField(h, "Notes");
    expect(within(builder()).getByRole("combobox", { name: "Match" })).toHaveValue("or");
    expect(within(row(1)).getByRole("combobox", { name: "Comparison" })).toHaveValue("ticked");
    expect(within(row(2)).getByRole("textbox", { name: "Other property name" })).toHaveValue("GONE");
    expect(within(row(2)).getByRole("img", { name: "No field of this project has this name." })).toBeInTheDocument();
    // Opening it changed nothing.
    expect(doc(h, NOTES_WHEN)).toBe('SHOW_NOTES = "1" or GONE <> "x"');
  });

  it("opens a complex condition in the text box unchanged, and the simple editor stays off until it can be read", async () => {
    const complex = 'SHOW_NOTES = "1" AND (DB_AUTH = "SQL" OR NOT Installed)';
    const h = await open(PAGES.replace("{ id: NOTES, label: Notes }", `{ id: NOTES, label: Notes, when: '${complex}' }`), "Database");
    await selectField(h, "Notes");
    expect(within(builder()).getByRole("textbox", { name: "Show only when (condition)" })).toHaveValue(complex);
    expect(within(builder()).getByText("This condition is too complex for the simple editor.")).toBeInTheDocument();
    expect(within(builder()).getByRole("button", { name: "Use the simple editor" })).toHaveAttribute("aria-disabled", "true");
    expect(doc(h, NOTES_WHEN)).toBe(complex);
    // Typing a text the builder can read turns the editor on again.
    const box = within(builder()).getByRole("textbox", { name: "Show only when (condition)" });
    fireEvent.change(box, { target: { value: 'DB_AUTH = "SQL"' } });
    fireEvent.blur(box);
    await waitFor(() => expect(doc(h, NOTES_WHEN)).toBe('DB_AUTH = "SQL"'), wait);
    await waitFor(() => expect(within(builder()).getByRole("button", { name: "Use the simple editor" })).not.toHaveAttribute("aria-disabled", "true"), wait);
    await userEvent.click(within(builder()).getByRole("button", { name: "Use the simple editor" }));
    expect(within(row(1)).getByRole("combobox", { name: "Value" })).toHaveValue("SQL");
  });

  it("can switch to the text and back, and removing the last row clears the key", async () => {
    const h = await open(PAGES.replace("{ id: NOTES, label: Notes }", "{ id: NOTES, label: Notes, when: SHOW_NOTES }"), "Database");
    await selectField(h, "Notes");
    expect(within(row(1)).getByRole("combobox", { name: "Comparison" })).toHaveValue("notEmpty");
    await userEvent.click(within(builder()).getByRole("button", { name: "Edit as text" }));
    expect(within(builder()).getByRole("textbox", { name: "Show only when (condition)" })).toHaveValue("SHOW_NOTES");
    expect(within(builder()).queryByText(/too complex/)).toBeNull();
    await userEvent.click(within(builder()).getByRole("button", { name: "Use the simple editor" }));
    await userEvent.click(within(row(1)).getByRole("button", { name: "Remove condition 1" }));
    await waitFor(() => expect(h.text()).not.toContain("when:"), wait);
    expect(within(builder()).getByText("Always")).toBeInTheDocument();
  });

  it("lists the fields of the current screen first and the others under their screen", async () => {
    const h = await open(`${PAGES}  - id: extra\n    title: Extra\n    blocks:\n      - field: { id: OTHER_FIELD, label: Other }\n      - field: { id: LAST, label: Last }\n`, "Extra");
    await selectField(h, "Last");
    await userEvent.click(within(builder()).getByRole("button", { name: "Add a condition" }));
    const select = within(row(1)).getByRole("combobox", { name: "Field" });
    expect(Array.from(select.querySelectorAll("optgroup")).map((g) => g.label)).toEqual(["Extra", "Database", "Installer"]);
  });
});

describe("Condition builder: button and launch", () => {
  it("is used for the `when` of a footer button", async () => {
    const h = await open(`${PAGES}    buttons:\n      - id: help\n        text: Get support\n        action:\n          open: https://example.com\n`, "Database");
    await userEvent.click(screen.getByRole("button", { name: "Get support" }));
    const more = within(props()).queryByRole("button", { name: /More options/ });
    if (more && more.getAttribute("aria-expanded") !== "true") await userEvent.click(more);
    expect(within(props()).queryByRole("textbox", { name: "Show when" })).toBeNull();
    const b = within(props()).getByRole("group", { name: "Show when" });
    await userEvent.click(within(b).getByRole("button", { name: "Add a condition" }));
    await userEvent.selectOptions(within(b).getByRole("combobox", { name: "Field" }), "SHOW_NOTES");
    await waitFor(() => expect(h.text()).toMatch(/id: help\n[\s\S]*when: SHOW_NOTES = "1"/), wait);
  });

  it("is used for the condition of the launch check box and writes the object form", async () => {
    const h = await open(`${HEAD}ui:\n  launchAfterInstall: bin/App.exe\n`, "Finished");
    await userEvent.click(document.querySelector("[data-block-part='launchApp']") as HTMLElement);
    const b = within(props()).getByRole("group", { name: "Offer only when" });
    await userEvent.click(within(b).getByRole("button", { name: "Add a condition" }));
    await userEvent.selectOptions(within(b).getByRole("combobox", { name: "Field" }), "Setup mode");
    await userEvent.selectOptions(within(b).getByRole("combobox", { name: "Comparison" }), "is a new install");
    await waitFor(() => expect(doc(h, ["ui", "launchAfterInstall"])).toEqual({ path: "bin/App.exe", when: "NOT INSTALLO_OLDER_FOUND" }), wait);
    await userEvent.click(within(b).getByRole("button", { name: "Remove condition 1" }));
    await waitFor(() => expect(doc(h, ["ui", "launchAfterInstall"])).toBe("bin/App.exe"), wait);
  });
});
