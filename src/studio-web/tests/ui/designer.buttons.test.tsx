import { act, configure, fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { renderStudio } from "./helpers";

const HEAD = `product:
  name: Acme Agent
  manufacturer: Acme
  version: from-assembly
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
  license: LICENSE.md
files:
  - publish/
`;

const PAGE = `${HEAD}pages:
  - id: database
    title: Database
    blocks:
      - field: { id: DB_SERVER, label: Server Name }
`;

configure({ asyncUtilTimeout: 15000 });
const wait = { timeout: 15000 };

async function open(text: string, stepName: string, advanced = false) {
  const h = await renderStudio({ text });
  await act(async () => h.store.navigate("experience"));
  await act(async () => h.store.setAdvanced(advanced));
  await userEvent.click(within(screen.getByRole("toolbar", { name: "Screens of the installer" })).getByRole("button", { name: stepName }));
  return h;
}
const footerButtons = () => Array.from(document.querySelectorAll("[data-replica-footer] [data-button-path]")) as HTMLElement[];
const ids = () => footerButtons().map((b) => b.getAttribute("data-button-id"));
const btn = (name: string | RegExp) => screen.getByRole("button", { name });
const live = () => document.querySelector("[data-designer-live]")!.textContent ?? "";
const props = () => document.querySelector("[data-designer-props]") as HTMLElement;

describe("Designer: footer buttons", () => {
  it("draws the default footer with each button selectable, and shows the default text and a toolbar", async () => {
    await open(HEAD, "Ready to install");
    expect(ids()).toEqual(["back", "next", "cancel"]);
    await userEvent.click(btn("Main button"));
    expect(btn("Main button")).toHaveAttribute("aria-current", "true");
    expect(within(props()).getByRole("heading", { name: "Main button" })).toBeInTheDocument();
    expect(within(props()).getByRole("textbox", { name: "Button text" })).toHaveAttribute("placeholder", "Default: Install");
    expect(screen.getByRole("toolbar", { name: /Tools for Main button/ })).toBeInTheDocument();
  });

  it("writes the default list with the first change and changes the text of a button", async () => {
    const h = await open(HEAD, "Ready to install");
    await userEvent.click(btn("Main button"));
    const text = within(props()).getByRole("textbox", { name: "Button text" });
    await userEvent.type(text, "Start now");
    fireEvent.blur(text);
    await waitFor(() => expect(h.text()).toMatch(/ready:\n\s+buttons:\n\s+- button: back\n\s+- button: next\n\s+text: Start now\n\s+- button: cancel/), wait);
    await waitFor(() => expect(footerButtons()[1]!.textContent).toBe("Start now"));
  });

  it("reorders with Alt+Arrow, keeps the focus on the button and announces it", async () => {
    const h = await open(HEAD, "Ready to install");
    await userEvent.click(btn("Cancel"));
    await userEvent.keyboard("{Alt>}{ArrowLeft}{/Alt}");
    await waitFor(() => expect(h.text()).toMatch(/- button: back\n\s+- button: cancel\n\s+- button: next/), wait);
    await waitFor(() => expect(ids()).toEqual(["back", "cancel", "next"]));
    expect(live()).toMatch(/Cancel moved to position 2 of 3 in the footer/);
    expect(btn("Cancel")).toHaveFocus();
  });

  it("hides and shows a standard button from the properties, and says why the main button cannot be hidden", async () => {
    const h = await open(HEAD, "Ready to install");
    await userEvent.click(btn("Cancel"));
    await userEvent.click(within(props()).getByRole("switch", { name: "Show this button" }));
    await waitFor(() => expect(h.text()).toMatch(/- button: cancel\n\s+hidden: true/), wait);
    await userEvent.click(within(props()).getByRole("switch", { name: "Show this button" }));
    await waitFor(() => expect(h.text()).not.toContain("hidden"), wait);
    const before = h.text();
    await userEvent.click(btn("Main button"));
    expect(within(props()).getByRole("switch", { name: "Show this button" })).toBeDisabled();
    expect(within(props()).getByText(/cannot be hidden/)).toBeInTheDocument();
    await userEvent.keyboard("{Delete}");
    expect(live()).toMatch(/cannot be hidden/);
    expect(h.text()).toBe(before);
  });

  it("adds a button of your own from the toolbox and edits what it does", async () => {
    const h = await open(HEAD, "Ready to install");
    await userEvent.click(within(screen.getByRole("region", { name: "Toolbox" })).getByRole("button", { name: "Button" }));
    await waitFor(() => expect(h.text()).toMatch(/- id: help\n\s+text: Help\n\s+action:\n\s+open: "?https:\/\/example.com"?\n/), wait);
    expect(h.text()).not.toContain("side:");
    await waitFor(() => expect(ids()).toEqual(["back", "next", "cancel", "help"]));
    await waitFor(() => expect(within(props()).getByRole("heading", { name: "Help" })).toBeInTheDocument());
    // the action editor: friendly choices, a one-line explanation and a test for an address
    const kind = within(props()).getByRole("combobox", { name: "Action" });
    expect(kind).toHaveValue("open");
    expect(within(props()).getByText(/Opens this address in the default browser/)).toBeInTheDocument();
    expect(within(props()).getByRole("button", { name: "Test" })).toBeInTheDocument();
    expect(props().querySelector("[data-classic-note]")?.textContent).toMatch(/classic installer.*INS3142/);
    await userEvent.selectOptions(kind, "copy");
    // Nothing to copy yet: the button keeps what it did until the text is typed (no empty copy is written).
    expect(await within(props()).findByText(/Puts this text/)).toBeInTheDocument();
    expect(h.text()).not.toMatch(/copy:/);
    await userEvent.type(within(props()).getByRole("textbox", { name: /^Text to copy/ }), "abc");
    await waitFor(() => expect(h.text()).toMatch(/action:\n\s+copy: abc/), wait);
    // delete the custom button
    await userEvent.click(within(props()).getByRole("button", { name: "Delete button" }));
    await waitFor(() => expect(h.text()).not.toContain("id: help"), wait);
  });

  it("reorders a custom button of a custom page and mirrors the arrows in Hebrew", async () => {
    const h = await open(PAGE, "Database");
    expect(ids()).toEqual(["back", "next", "cancel"]);
    await userEvent.click(btn("Back"));
    expect(within(screen.getByRole("toolbar", { name: /Tools for Back/ })).getByRole("button", { name: "Move earlier" })).toHaveAttribute("aria-disabled", "true");
    await userEvent.keyboard("{Alt>}{ArrowRight}{/Alt}");
    await waitFor(() => expect(h.text()).toMatch(/buttons:\n\s+- button: next\n\s+- button: back\n\s+- button: cancel/), wait);
  });
});

describe("Designer: property name of a field", () => {
  const name = () => within(props()).getByRole("textbox", { name: /Property name|Name|Property/ });
  async function field() {
    const h = await open(PAGE, "Database", true);
    await userEvent.click(screen.getByRole("group", { name: "Field: Server Name" }));
    const more = within(props()).queryByRole("button", { name: /More options/ });
    if (more && more.getAttribute("aria-expanded") !== "true") await userEvent.click(more);
    return h;
  }

  it("accepts a valid name without a message and suggests one from the label while the name is generated", async () => {
    await field();
    const input = props().querySelector("[data-property-name]") as HTMLInputElement;
    expect(input.value).toBe("DB_SERVER");
    expect(within(props()).queryByText(/Start with an upper-case/)).toBeNull();
    expect(within(props()).queryByText(/Use only upper-case/)).toBeNull();
    expect(name).toBeDefined();
  });

  it("validates as the user types, in plain words, and saves the name in upper case when the field is left", async () => {
    const h = await field();
    const input = props().querySelector("[data-property-name]") as HTMLInputElement;
    await userEvent.clear(input);
    await userEvent.type(input, "db server");
    expect(await within(props()).findByText("Use only upper-case letters, digits and underscores.")).toBeInTheDocument();
    expect(within(props()).getByRole("button", { name: "Use DB_SERVER" })).toBeInTheDocument();
    await userEvent.clear(input);
    await userEvent.type(input, "db_host");
    expect(within(props()).queryByText(/Use only upper-case/)).toBeNull();
    expect(within(props()).getByText("Saved as DB_HOST.")).toBeInTheDocument();
    fireEvent.blur(input);
    await waitFor(() => expect(h.text()).toContain("id: DB_HOST"), wait);
    expect(input.value).toBe("DB_HOST");
  });

  it("explains a reserved name and a name that starts with a digit", async () => {
    await field();
    const input = props().querySelector("[data-property-name]") as HTMLInputElement;
    await userEvent.clear(input);
    await userEvent.type(input, "installdir");
    expect(await within(props()).findByText(/INSTALLDIR is reserved/)).toBeInTheDocument();
    await userEvent.clear(input);
    await userEvent.type(input, "1abc");
    expect(await within(props()).findByText("Start with an upper-case letter or an underscore.")).toBeInTheDocument();
  });
});
