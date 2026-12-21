// New elements of the screen designer (button, divider, callout, list, multi-line field) and the "Appearance" section of every element.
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
const PAGE = `${HEAD}pages:
  - id: database
    title: Database
    blocks:
      - text: Welcome to the setup
`;
const BLOCKS = ["pages", 0, "blocks"];

configure({ asyncUtilTimeout: 15000 });
const wait = { timeout: 15000 };
const strip = () => screen.getByRole("toolbar", { name: "Screens of the installer" });
const toolbox = () => screen.getByRole("region", { name: "Toolbox" });
const props = () => document.querySelector("[data-designer-props]") as HTMLElement;
const get = (h: { text: () => string }, path: (string | number)[]) => new YamlDoc(h.text()).get(path);
const block = (name: string | RegExp) => screen.getByRole("group", { name });
const replica = (key: string) => document.querySelector(`[data-block-path='pages.0.blocks.${key}']`) as HTMLElement;
const appearance = () => within(props()).getByRole("region", { name: "Appearance" });

async function open(text: string, advanced = false) {
  const h = await renderStudio({ text });
  await act(async () => h.store.navigate("experience"));
  await act(async () => h.store.setAdvanced(advanced));
  await userEvent.click(within(strip()).getByRole("button", { name: "Database" }));
  return h;
}

async function openAppearance() {
  const toggle = within(appearance()).getByRole("button", { name: /Appearance/ });
  if (toggle.getAttribute("aria-expanded") !== "true") await userEvent.click(toggle);
  return appearance();
}

async function typeNumber(box: HTMLElement, value: string) {
  await userEvent.clear(box);
  await userEvent.type(box, value);
  fireEvent.blur(box);
}

describe("Designer: new elements", () => {
  it("adds a button with a generated id, a divider, a callout and a list, each writing the contract YAML", async () => {
    const h = await open(PAGE);
    const tool = (name: string) => within(toolbox()).getByRole("button", { name });
    await userEvent.click(tool("Screen button"));
    await waitFor(() => expect(get(h, [...BLOCKS, 1])).toEqual({ button: "Help", id: "button-1" }), wait);
    await userEvent.click(tool("Screen button"));
    await waitFor(() => expect(get(h, [...BLOCKS, 2])).toEqual({ button: "Help", id: "button-2" }), wait);
    await userEvent.click(tool("Divider"));
    await waitFor(() => expect(get(h, [...BLOCKS, 3])).toEqual({ divider: true }), wait);
    await userEvent.click(tool("Callout"));
    await waitFor(() => expect(get(h, [...BLOCKS, 4])).toEqual({ callout: "Please read this before you continue." }), wait);
    await userEvent.click(tool("List"));
    await waitFor(() => expect(get(h, [...BLOCKS, 5])).toEqual({ list: ["New item", "New item"] }), wait);
    expect(replica("1").querySelector("[data-replica-button='block']")).not.toBeNull();
    expect(replica("3").querySelector("[data-divider]")).not.toBeNull();
    expect(replica("4").querySelector("[data-callout-kind='info']")).not.toBeNull();
    expect(replica("5").querySelectorAll("li")).toHaveLength(2);
  });

  it("keeps the button tool disabled on the progress screen, with the reason", async () => {
    await renderStudio({ text: PAGE }).then(async (h) => {
      await act(async () => h.store.navigate("experience"));
      await userEvent.click(within(strip()).getByRole("button", { name: "Progress" }));
    });
    const tool = within(toolbox()).getByRole("button", { name: "Screen button" });
    expect(tool).toHaveAttribute("data-tool-disabled", "button");
    await userEvent.click(tool);
    expect(document.querySelector("[data-block-kind='button']")).toBeNull();
  });

  it("edits a button: text, style, and a gentle hint until it has a click rule", async () => {
    const h = await open(`${PAGE}      - button: Help\n        id: button-1\n`);
    await userEvent.click(block("Button: Help"));
    const p = within(props());
    expect(p.getByText(/Nothing happens when this button is clicked yet/)).toBeInTheDocument();
    await userEvent.selectOptions(p.getByRole("combobox", { name: "Style" }), "Main");
    await waitFor(() => expect(get(h, [...BLOCKS, 1, "style"])).toBe("primary"), wait);
    expect(replica("1").querySelector("[data-button-style='primary']")).not.toBeNull();
    await userEvent.click(p.getByRole("button", { name: "What happens on click" }));
    await waitFor(() => expect(get(h, ["pages", 0, "actions"])).toEqual([{ on: "click", target: "button-1", open: "https://example.com" }]), wait);
    expect(p.queryByText(/Nothing happens when this button is clicked yet/)).toBeNull();
  });

  it("edits the items of a list: text, add, move and remove, and the marker", async () => {
    const h = await open(`${PAGE}      - list: [One, Two]\n`);
    await userEvent.click(block("List: One"));
    const p = within(props());
    await userEvent.selectOptions(p.getByRole("combobox", { name: "Marker" }), "Number");
    await waitFor(() => expect(get(h, [...BLOCKS, 1, "marker"])).toBe("number"), wait);
    expect(replica("1").querySelector("[data-list-marker='number']")).not.toBeNull();
    const first = p.getByRole("textbox", { name: "Item 1" });
    await userEvent.clear(first);
    await userEvent.type(first, "Uno");
    fireEvent.blur(first);
    await waitFor(() => expect(get(h, [...BLOCKS, 1, "list"])).toEqual(["Uno", "Two"]), wait);
    await userEvent.click(p.getByRole("button", { name: "Add item" }));
    await waitFor(() => expect(get(h, [...BLOCKS, 1, "list"])).toEqual(["Uno", "Two", "New item"]), wait);
    await userEvent.click(p.getByRole("button", { name: "Move item 3 up" }));
    await waitFor(() => expect(get(h, [...BLOCKS, 1, "list"])).toEqual(["Uno", "New item", "Two"]), wait);
    await userEvent.click(p.getByRole("button", { name: "Delete item 2" }));
    await waitFor(() => expect(get(h, [...BLOCKS, 1, "list"])).toEqual(["Uno", "Two"]), wait);
  });

  it("offers a multi-line field type with rows 2 to 8 (3 is the default and is not written), and the replica grows with it", async () => {
    const h = await open(`${PAGE}      - field: { id: NOTES, label: Notes }\n`, true);
    await userEvent.click(block("Field: Notes"));
    const p = within(props());
    await userEvent.selectOptions(p.getByRole("combobox", { name: "Type" }), "Multi-line text");
    await waitFor(() => expect(get(h, [...BLOCKS, 1, "field", "type"])).toBe("multiline"), wait);
    expect(replica("1").querySelector("[data-multiline-rows='3']")).not.toBeNull();
    await typeNumber(p.getByRole("spinbutton", { name: /Lines/ }), "5");
    await waitFor(() => expect(get(h, [...BLOCKS, 1, "field", "rows"])).toBe(5), wait);
    expect(replica("1").querySelector("[data-multiline-rows='5']")).not.toBeNull();
    await typeNumber(p.getByRole("spinbutton", { name: /Lines/ }), "30");
    await waitFor(() => expect(get(h, [...BLOCKS, 1, "field", "rows"])).toBe(8), wait);
    await typeNumber(p.getByRole("spinbutton", { name: /Lines/ }), "3");
    await waitFor(() => expect(get(h, [...BLOCKS, 1, "field", "rows"])).toBeUndefined(), wait);
  });
});

describe("Designer: appearance", () => {
  it("writes size, weight, a theme color, a custom hex, align and width, draws them on the canvas and removes them again", async () => {
    const h = await open(PAGE);
    await userEvent.click(block("Text: Welcome to the setup"));
    const a = await openAppearance();
    const q = within(a);
    // The default size is the placeholder.
    expect(q.getByRole("spinbutton", { name: "Size (pt)" })).toHaveAttribute("placeholder", "10.5");
    await typeNumber(q.getByRole("spinbutton", { name: "Size (pt)" }), "21");
    await waitFor(() => expect(get(h, [...BLOCKS, 0, "appearance", "size"])).toBe(21), wait);
    expect(replica("0").style.fontSize).toBe("28px");
    await userEvent.click(q.getByRole("button", { name: "Bold" }));
    await waitFor(() => expect(get(h, [...BLOCKS, 0, "appearance", "weight"])).toBe("bold"), wait);
    expect(replica("0").style.fontWeight).toBe("700");
    await userEvent.click(q.getByRole("button", { name: "Italic" }));
    await waitFor(() => expect(get(h, [...BLOCKS, 0, "appearance", "italic"])).toBe(true), wait);
    expect(replica("0").style.fontStyle).toBe("italic");
    // A theme color is written by its name and follows light and dark through the replica's own colors.
    const color = within(q.getByRole("group", { name: "Color" }));
    await userEvent.click(color.getByRole("button", { name: "Success" }));
    await waitFor(() => expect(get(h, [...BLOCKS, 0, "appearance", "color"])).toBe("success"), wait);
    expect(replica("0").getAttribute("style")).toContain("var(--ir-success)");
    // A custom color is a fixed #RRGGBB.
    await userEvent.click(color.getByRole("button", { name: "Custom" }));
    expect(color.getByText(/does not follow light or dark/)).toBeInTheDocument();
    const hex = color.getByRole("textbox", { name: "Hex color" });
    await userEvent.type(hex, "#ff8800{Enter}");
    await waitFor(() => expect(get(h, [...BLOCKS, 0, "appearance", "color"])).toBe("#FF8800"), wait);
    expect(replica("0").style.color).toMatch(/#ff8800|rgb\(255, 136, 0\)/i);
    await userEvent.click(q.getByRole("button", { name: "Center" }));
    await waitFor(() => expect(get(h, [...BLOCKS, 0, "appearance", "align"])).toBe("center"), wait);
    expect(replica("0").style.textAlign).toBe("center");
    fireEvent.change(q.getByRole("slider", { name: "Width" }), { target: { value: "50" } });
    await waitFor(() => expect(get(h, [...BLOCKS, 0, "appearance", "width"])).toBe(50), wait);
    expect(replica("0").style.width).toBe("50%");
    // Box and spacing.
    await typeNumber(q.getByRole("spinbutton", { name: "Padding" }), "12");
    await waitFor(() => expect(get(h, [...BLOCKS, 0, "appearance", "padding"])).toBe(12), wait);
    expect(replica("0").style.padding).toBe("12px");
    await typeNumber(q.getByRole("spinbutton", { name: "Space before" }), "20");
    await waitFor(() => expect(get(h, [...BLOCKS, 0, "appearance", "spaceBefore"])).toBe(20), wait);
    expect(replica("0").style.marginTop).toBe("20px");
    // Back to the defaults: the key goes away (pressing a pressed choice, the default button, a full width slider, an empty box).
    await userEvent.click(q.getByRole("button", { name: "Bold" }));
    await waitFor(() => expect(get(h, [...BLOCKS, 0, "appearance", "weight"])).toBeUndefined(), wait);
    await userEvent.click(color.getByRole("button", { name: "Default" }));
    await waitFor(() => expect(get(h, [...BLOCKS, 0, "appearance", "color"])).toBeUndefined(), wait);
    fireEvent.change(q.getByRole("slider", { name: "Width" }), { target: { value: "100" } });
    await waitFor(() => expect(get(h, [...BLOCKS, 0, "appearance", "width"])).toBeUndefined(), wait);
    await userEvent.clear(q.getByRole("spinbutton", { name: "Size (pt)" }));
    fireEvent.blur(q.getByRole("spinbutton", { name: "Size (pt)" }));
    await waitFor(() => expect(get(h, [...BLOCKS, 0, "appearance", "size"])).toBeUndefined(), wait);
    // Reset appearance takes the whole map out.
    await userEvent.click(q.getByRole("button", { name: "Reset appearance" }));
    await waitFor(() => expect(get(h, [...BLOCKS, 0, "appearance"])).toBeUndefined(), wait);
    expect(h.text()).not.toContain("appearance:");
    expect(q.queryByRole("button", { name: "Reset appearance" })).toBeNull();
  });

  it("removes the appearance map when its last key goes", async () => {
    const h = await open(`${PAGE.replace("- text: Welcome to the setup", "- text: Welcome to the setup\n        appearance: { italic: true }")}`);
    await userEvent.click(block("Text: Welcome to the setup"));
    const q = within(await openAppearance());
    await userEvent.click(q.getByRole("button", { name: "Italic" }));
    await waitFor(() => expect(h.text()).not.toContain("appearance"), wait);
  });

  it("shows only the controls that apply: nothing about text on an image, only a line color on a divider", async () => {
    await open(`${PAGE}      - image: assets/logo.png\n      - divider: true\n      - spacer: small\n`);
    await userEvent.click(block(/^Image/));
    let q = within(await openAppearance());
    expect(q.queryByRole("spinbutton", { name: "Size (pt)" })).toBeNull();
    expect(q.queryByRole("group", { name: "Text" })).toBeNull();
    expect(q.queryByRole("button", { name: "Bold" })).toBeNull();
    expect(q.queryByRole("group", { name: "Color" })).toBeNull();
    expect(q.queryByRole("group", { name: "Background" })).toBeNull();
    expect(q.getByRole("group", { name: "Border color" })).toBeInTheDocument();
    expect(q.getByRole("spinbutton", { name: "Corner radius" })).toBeInTheDocument();
    expect(q.queryByRole("spinbutton", { name: "Padding" })).toBeNull();
    expect(q.queryByRole("slider", { name: "Width" })).toBeNull();
    expect(q.getByRole("spinbutton", { name: "Space after" })).toBeInTheDocument();
    await userEvent.click(block(/^Divider/));
    q = within(await openAppearance());
    expect(q.getByRole("group", { name: "Line color" })).toBeInTheDocument();
    expect(q.queryByRole("spinbutton", { name: "Size (pt)" })).toBeNull();
    expect(q.queryByRole("group", { name: "Box" })).toBeNull();
    expect(q.getByRole("spinbutton", { name: "Space before" })).toBeInTheDocument();
    await userEvent.click(block(/^Space/));
    q = within(await openAppearance());
    expect(q.queryByRole("group", { name: "Text" })).toBeNull();
    expect(q.queryByRole("group", { name: "Box" })).toBeNull();
    expect(q.getByRole("spinbutton", { name: "Space before" })).toBeInTheDocument();
  });

  it("draws a button's box and a field label's text keys on the element they belong to", async () => {
    const h = await open(`${PAGE}      - button: Help\n        id: button-1\n      - field: { id: NAME, label: Name }\n`);
    await userEvent.click(block("Button: Help"));
    let q = within(await openAppearance());
    expect(q.queryByRole("spinbutton", { name: "Padding" })).toBeNull();
    await typeNumber(q.getByRole("spinbutton", { name: "Corner radius" }), "20");
    await waitFor(() => expect(get(h, [...BLOCKS, 1, "appearance", "radius"])).toBe(20), wait);
    expect((replica("1").querySelector("[data-replica-button='block']") as HTMLElement).style.borderRadius).toBe("20px");
    await userEvent.click(block("Field: Name"));
    q = within(await openAppearance());
    expect(q.queryByRole("group", { name: "Box" })).toBeNull();
    await userEvent.click(q.getByRole("button", { name: "Semibold" }));
    // On a field the map lives in the field map, next to `when`.
    await waitFor(() => expect(get(h, [...BLOCKS, 2, "field", "appearance", "weight"])).toBe("semibold"), wait);
    expect((replica("2").querySelector("[data-edit='label']") as HTMLElement).style.fontWeight).toBe("600");
  });
});
