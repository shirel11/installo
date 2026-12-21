// The "Actions" section of the designer: rules of a screen as cards, quick buttons that add one, show or hide, ids of links, badges on the canvas.
import { act, configure, fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { renderStudio } from "./helpers";

const HEAD = `product:
  name: Contoso Agent
  manufacturer: Contoso
  version: 1.0.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
  license: LICENSE.md
files:
  - publish/
`;
const FINISH = `${HEAD}ui:
  screens:
    finish:
      blocks:
        - field: { id: SHOW_NOTES, label: Show notes, type: checkbox }
        - link: Support
          url: https://example.com
        - text: Done
`;
const PAGE = `${HEAD}pages:
  - id: database
    title: Database
    blocks:
      - field: { id: SHOW_NOTES, label: Show notes, type: checkbox }
      - link: Support
        url: https://example.com
`;

configure({ asyncUtilTimeout: 15000 });
const wait = { timeout: 15000 };
const strip = () => screen.getByRole("toolbar", { name: "Screens of the installer" });
const props = () => document.querySelector("[data-designer-props]") as HTMLElement;
const panel = () => within(props()).getByRole("region", { name: "Actions" });
const get = (h: { text: () => string }, path: (string | number)[]) => new YamlDoc(h.text()).get(path);
const FINISH_ACTIONS = ["ui", "screens", "finish", "actions"];

async function open(text: string, step: string) {
  const h = await renderStudio({ text });
  await act(async () => h.store.navigate("experience"));
  await act(async () => h.store.setAdvanced(true));
  await userEvent.click(within(strip()).getByRole("button", { name: step }));
  return h;
}
const quick = (name: string) => within(panel()).getByRole("button", { name });
const card = (n: number) => within(panel()).getByRole("group", { name: `Action ${n}` });

describe("Designer: actions", () => {
  it("adds 'Open a file' for a ticked check box on the finish screen and writes the path", async () => {
    const h = await open(FINISH, "Finished");
    await userEvent.click(screen.getByRole("group", { name: "Field: Show notes" }));
    expect(within(panel()).getByText(/No action uses this element yet/)).toBeInTheDocument();
    await userEvent.click(quick("Open a file"));
    await waitFor(() => expect(get(h, FINISH_ACTIONS)).toEqual([{ on: "next", when: 'SHOW_NOTES = "1"', open: "" }]), wait);
    // The card reads as a sentence: when, if, then.
    const c = card(1);
    expect(within(c).getByRole("combobox", { name: "Moment" })).toHaveValue("next");
    expect(within(c).getByRole("combobox", { name: "Action" })).toHaveValue("file");
    expect(within(c).getByText("File is required.")).toBeInTheDocument();
    const path = within(c).getByRole("textbox", { name: "File in the install folder" });
    await userEvent.type(path, "docs/ReleaseNotes.html");
    fireEvent.blur(path);
    await waitFor(() => expect(get(h, FINISH_ACTIONS)).toEqual([{ on: "next", when: 'SHOW_NOTES = "1"', open: "docs/ReleaseNotes.html" }]), wait);
    expect(within(within(c).getByRole("combobox", { name: "Moment" })).getByRole("option", { name: "Finish is clicked" })).toBeInTheDocument();
  });

  it("gives a link that has no id one when its first click rule is added", async () => {
    const h = await open(PAGE, "Database");
    await userEvent.click(screen.getByRole("group", { name: "Link: Support" }));
    await userEvent.click(quick("Open a link"));
    await waitFor(() => expect(get(h, ["pages", 0, "actions"])).toEqual([{ on: "click", target: "link-1", open: "https://example.com" }]), wait);
    expect(get(h, ["pages", 0, "blocks", 1, "id"])).toBe("link-1");
    expect(within(card(1)).getByRole("combobox", { name: "Moment" })).toHaveValue("click:link-1");
  });

  it("picks a click trigger of a link that has no id from the When list and writes the id", async () => {
    const h = await open(`${PAGE}    actions:\n      - { on: enter, copy: hello }\n`, "Database");
    await userEvent.selectOptions(within(card(1)).getByRole("combobox", { name: "Moment" }), "Support is clicked");
    await waitFor(() => expect(get(h, ["pages", 0, "blocks", 1, "id"])).toBe("link-1"), wait);
    expect(get(h, ["pages", 0, "actions"])).toEqual([{ on: "click", target: "link-1", copy: "hello" }]);
  });

  it("reorders, duplicates and deletes, and removes the key with the last rule", async () => {
    const h = await open(`${FINISH}      actions:\n        - { on: enter, copy: a }\n        - { on: next, copy: b }\n`, "Finished");
    const copies = () => (get(h, FINISH_ACTIONS) as { copy: string }[] | undefined)?.map((r) => r.copy);
    await userEvent.click(within(card(1)).getByRole("button", { name: "Move action later" }));
    await waitFor(() => expect(copies()).toEqual(["b", "a"]), wait);
    await userEvent.click(within(card(2)).getByRole("button", { name: "Duplicate action" }));
    await waitFor(() => expect(copies()).toEqual(["b", "a", "a"]), wait);
    await userEvent.click(within(card(3)).getByRole("button", { name: "Delete action" }));
    await userEvent.click(within(card(2)).getByRole("button", { name: "Delete action" }));
    await userEvent.click(within(card(1)).getByRole("button", { name: "Delete action" }));
    await waitFor(() => expect(get(h, FINISH_ACTIONS)).toBeUndefined(), wait);
    expect(h.text()).not.toContain("actions:");
    expect(within(panel()).getByText(/An action makes something happen/)).toBeInTheDocument();
    expect(within(panel()).getByText(/when Finish is clicked, if 'Show release notes' is ticked, open a file/)).toBeInTheDocument();
  });

  it("does not offer 'Go to a screen' on the finish screen, and says why; it is offered on a page", async () => {
    await open(`${FINISH}      actions:\n        - { on: next, copy: a }\n`, "Finished");
    expect(quick("Go to a screen")).toHaveAttribute("aria-disabled", "true");
    expect(within(panel()).getByText(/cannot jump to another screen/)).toBeInTheDocument();
    expect(within(within(card(1)).getByRole("combobox", { name: "Action" })).queryByRole("option", { name: "Go to a screen" })).toBeNull();
    expect(quick("Open a file")).not.toHaveAttribute("aria-disabled", "true");
  });

  it("offers 'Go to a screen' and 'Open a file' (a file carried in the installer) on a page, and starts with Next", async () => {
    const h = await open(PAGE, "Database");
    expect(quick("Open a file")).not.toHaveAttribute("aria-disabled", "true");
    await userEvent.click(quick("Go to a screen"));
    await waitFor(() => expect(get(h, ["pages", 0, "actions", 0, "on"])).toBe("next"), wait);
    expect(get(h, ["pages", 0, "actions", 0, "goto"])).toBe("database");
  });

  it("writes the `when` of the chosen block with 'Show or hide'", async () => {
    const h = await open(FINISH, "Finished");
    await userEvent.click(screen.getByRole("group", { name: "Field: Show notes" }));
    await userEvent.click(quick("Show or hide"));
    const picker = within(panel()).getByRole("group", { name: "Show or hide an element" });
    expect(within(picker).getByText(/same as "Show only when" on that element/)).toBeInTheDocument();
    await userEvent.selectOptions(within(picker).getByRole("combobox", { name: "Element" }), "Link: Support");
    // The selected field is the default condition.
    expect(within(picker).getByRole("combobox", { name: "Comparison" })).toHaveValue("ticked");
    await userEvent.click(within(picker).getByRole("button", { name: "Apply" }));
    await waitFor(() => expect(get(h, ["ui", "screens", "finish", "blocks", 1, "when"])).toBe('SHOW_NOTES = "1"'), wait);
    expect(get(h, FINISH_ACTIONS)).toBeUndefined();
  });

  it("removes the rules of a link when the link is deleted, and says so", async () => {
    const text = `${FINISH.replace("- link: Support", "- id: sup\n          link: Support")}      actions:\n        - { on: click, target: sup, open: https://a.io }\n        - { on: next, copy: keep }\n`;
    const h = await open(text, "Finished");
    await userEvent.click(screen.getByRole("group", { name: "Link: Support" }));
    await userEvent.click(within(props()).getByRole("button", { name: "Delete" }));
    await waitFor(() => expect(get(h, FINISH_ACTIONS)).toEqual([{ on: "next", copy: "keep" }]), wait);
    expect(get(h, ["ui", "screens", "finish", "blocks"])).toHaveLength(2);
    expect(document.querySelector("[data-designer-live]")!.textContent).toMatch(/Deleted Link: Support and the 1 actions that used it/);
  });

  it("shows a bolt badge with the number of rules on the elements that have some", async () => {
    await open(`${FINISH.replace("- link: Support", "- id: sup\n          link: Support")}      actions:\n        - { on: next, when: 'SHOW_NOTES = "1"', open: a.html }\n        - { on: change, target: SHOW_NOTES, copy: x }\n        - { on: click, target: sup, copy: y }\n`, "Finished");
    const badges = Array.from(document.querySelectorAll("[data-actions-badge]")).map((b) => b.textContent);
    expect(badges).toEqual(["2", "1"]);
    expect(document.querySelector("[data-actions-badge]")!.closest("[data-designer-overlay]")).not.toBeNull();
  });

  it("lists the rules of the selected element first and 'All actions' switches to the screen list", async () => {
    await open(`${FINISH}      actions:\n        - { on: enter, copy: a }\n        - { on: change, target: SHOW_NOTES, copy: b }\n`, "Finished");
    await userEvent.click(screen.getByRole("group", { name: "Field: Show notes" }));
    expect(within(panel()).getAllByRole("group", { name: /^Action \d$/ })).toHaveLength(1);
    await userEvent.click(within(panel()).getByRole("button", { name: "All actions of this screen (2)" }));
    expect(within(panel()).getAllByRole("group", { name: /^Action \d$/ })).toHaveLength(2);
  });

  it("explains why the progress screen has no actions", async () => {
    await open(HEAD, "Progress");
    expect(within(panel()).getByText(/takes no actions/)).toBeInTheDocument();
    expect(within(panel()).queryByRole("button", { name: "Open a link" })).toBeNull();
  });

  it("does not offer a Next trigger on the maintenance screen", async () => {
    const h = await open(HEAD, "Modify, repair or remove");
    await userEvent.click(quick("Show a message"));
    await waitFor(() => expect(get(h, ["ui", "screens", "maint", "actions"])).toEqual([{ on: "enter", message: "" }]), wait);
    expect(within(within(card(1)).getByRole("combobox", { name: "Moment" })).queryByRole("option", { name: /Next/ })).toBeNull();
  });

  it("renames the target of change rules when the field is renamed", async () => {
    const h = await open(`${FINISH}      actions:\n        - { on: change, target: SHOW_NOTES, copy: b }\n`, "Finished");
    await userEvent.click(screen.getByRole("group", { name: "Field: Show notes" }));
    const more = within(props()).queryByRole("button", { name: /More options/ });
    if (more && more.getAttribute("aria-expanded") !== "true") await userEvent.click(more);
    const name = within(props()).getByRole("textbox", { name: "Property name" });
    await userEvent.clear(name);
    await userEvent.type(name, "RELEASE_NOTES");
    fireEvent.blur(name);
    await waitFor(() => expect(get(h, ["ui", "screens", "finish", "blocks", 0, "field", "id"])).toBe("RELEASE_NOTES"), wait);
    expect(get(h, FINISH_ACTIONS)).toEqual([{ on: "change", target: "RELEASE_NOTES", copy: "b" }]);
  });
});
