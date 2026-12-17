// Regression tests of the end-to-end bugs of the screen designer (D1 to D15) that need the whole Studio.
import { act, configure, fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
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
const PAGE = `pages:
  - id: database
    title: Database
    blocks:
      - text: Welcome
      - field: { id: DB_SERVER, label: Server }
      - spacer: small
`;
const BOTH = `${HEAD}ui:\n  languages: [en, he]\n${PAGE}`;
const HE_DEFAULT = `${HEAD}ui:\n  languages: [he, en]\n${PAGE}`;

configure({ asyncUtilTimeout: 15000 });
const wait = { timeout: 15000 };

async function open(text: string, step?: string, opts: { locale?: "en" | "he" } = {}) {
  const h = await renderStudio({ text, locale: opts.locale });
  await act(async () => h.store.navigate("experience"));
  await act(async () => h.store.setAdvanced(false));
  if (step) {
    await userEvent.click(within(strip()).getByRole("button", { name: step }));
    await waitFor(() => expect(within(strip()).getByRole("button", { name: step })).toHaveAttribute("aria-current", "step"));
  }
  return h;
}
const strip = () => screen.getByRole("toolbar", { name: /Screens of the installer|מסכי ההתקנה/ });
const toolbox = () => screen.getByRole("region", { name: "Toolbox" });
const tool = (name: string) => within(toolbox()).getByRole("button", { name });
const block = (name: string | RegExp) => screen.getByRole("group", { name });
const live = () => document.querySelector("[data-designer-live]")!.textContent ?? "";
const props = () => document.querySelector("[data-designer-props]") as HTMLElement;
const footerButtons = () => Array.from(document.querySelectorAll("[data-replica-footer] [data-button-path]")) as HTMLElement[];

describe("D1: new content is written in the language of the project, not of the Studio", () => {
  it("writes an English page, text and button while the Studio is in Hebrew, when the project says its language is English", async () => {
    // Without an explicit project language the Studio language is used (round 2); an explicit one wins.
    const h = await open(`${HEAD}ui:\n  languages: [en]\n${PAGE}`, undefined, { locale: "he" });
    await userEvent.click(document.querySelector("[data-flow-add]") ?? within(strip()).getAllByRole("button").find((b) => b.getAttribute("aria-label")?.length === undefined && /^(מסך|Screen)$/.test(b.textContent ?? ""))!);
    await waitFor(() => expect(h.text()).toMatch(/title: New page\n\s+blocks:\n\s+- text: New text/), wait);
    expect(h.text()).not.toContain("מסך חדש");
  });

  it("writes Hebrew when the project default is Hebrew, with no invented image, action or empty column", async () => {
    const h = await open(HE_DEFAULT, "Database");
    await userEvent.click(tool("Image"));
    await waitFor(() => expect(h.text()).toMatch(/- image: ""/), wait);
    expect(h.text()).not.toContain("assets/image.png");
    await userEvent.click(tool("Test button"));
    await waitFor(() => expect(h.text()).toMatch(/label: הפעלה/), wait);
    expect(h.text()).not.toContain("test-port");
    await userEvent.click(tool("Two columns"));
    await waitFor(() => expect(h.text()).toMatch(/columns:\n\s+- - text: טקסט חדש\n\s+- - text: טקסט חדש/), wait);
    expect(h.text()).not.toMatch(/- \[\]/);
    await userEvent.click(tool("Text"));
    await waitFor(() => expect(h.text()).toContain("text: טקסט חדש"), wait);
    // The page and the footer button of the project language too.
    await userEvent.click(tool("Button"));
    await waitFor(() => expect(h.text()).toMatch(/- id: help\n\s+text: עזרה/), wait);
  });

  it("shows a choose-an-image state for an image with no file, and says what to do in the properties", async () => {
    await open(HE_DEFAULT, "Database");
    await userEvent.click(tool("Image"));
    await waitFor(() => expect(document.querySelector("[data-image-empty]")).not.toBeNull(), wait);
    await waitFor(() => expect(within(props()).getByText(/Choose an image/)).toBeInTheDocument(), wait);
  });
});

describe("D2: a text edited on another language than the default is a translation", () => {
  it("turns an in-place edit on the Hebrew canvas into a text key, and the English canvas keeps the old text", async () => {
    const h = await open(BOTH, "Database");
    await userEvent.click(screen.getByRole("button", { name: "עברית" }));
    await userEvent.dblClick(block("Text: Welcome").querySelector("[data-edit='text']") as HTMLElement);
    const box = await screen.findByRole("textbox", { name: "Edit text: Text: Welcome" });
    await userEvent.clear(box);
    await userEvent.type(box, "שלום{Enter}");
    await waitFor(() => expect(h.text()).toContain("text: ${text:welcome}"), wait);
    expect(h.text()).toMatch(/texts:\n\s+welcome:\n\s+en: Welcome\n\s+he: שלום/);
    expect(live()).toContain("Saved as a Hebrew translation");
    // The Undo of the message goes back to the plain text.
    await userEvent.click(screen.getAllByRole("button", { name: "Undo" })[0]!);
    await waitFor(() => expect(h.text()).toBe(BOTH), wait);
    // Edit again, then look at English.
    await userEvent.dblClick(block("Text: Welcome").querySelector("[data-edit='text']") as HTMLElement);
    const again = await screen.findByRole("textbox", { name: "Edit text: Text: Welcome" });
    await userEvent.clear(again);
    await userEvent.type(again, "שלום{Enter}");
    await waitFor(() => expect(h.text()).toContain("${text:welcome}"), wait);
    await userEvent.click(screen.getByRole("button", { name: "English" }));
    await waitFor(() => expect(document.querySelector("[data-block-path] [data-edit='text']")!.textContent).toBe("Welcome"), wait);
  });

  it("does the same from the properties pane, saving when the field is left", async () => {
    const h = await open(BOTH, "Database");
    await userEvent.click(screen.getByRole("button", { name: "עברית" }));
    await userEvent.click(block("Text: Welcome"));
    const field = within(props()).getByRole("textbox", { name: /^Text/ });
    expect(within(props()).getByText(/saved as a Hebrew translation/)).toBeInTheDocument();
    await userEvent.clear(field);
    await userEvent.type(field, "ברוכים הבאים");
    expect(h.text()).not.toContain("ברוכים");
    fireEvent.blur(field);
    await waitFor(() => expect(h.text()).toMatch(/en: Welcome\n\s+he: ברוכים הבאים/), wait);
  });

  it("keeps a plain edit plain on the default language, with a note and a Translate button", async () => {
    const h = await open(BOTH, "Database");
    await userEvent.click(block("Text: Welcome"));
    expect(within(props()).getByText("Not translated: this text is the same in every language.")).toBeInTheDocument();
    await userEvent.dblClick(block("Text: Welcome").querySelector("[data-edit='text']") as HTMLElement);
    const box = await screen.findByRole("textbox", { name: "Edit text: Text: Welcome" });
    await userEvent.clear(box);
    await userEvent.type(box, "Hi{Enter}");
    await waitFor(() => expect(h.text()).toContain("- text: Hi"), wait);
    expect(h.text()).not.toContain("texts:");
    await userEvent.click(within(props()).getByRole("button", { name: "Turn into a translation key" }));
    await waitFor(() => expect(h.text()).toMatch(/text: \$\{text:hi\}/), wait);
    expect(h.text()).toMatch(/texts:\n\s+hi:\n\s+en: Hi/);
  });

  it("changes nothing for a project with one language", async () => {
    const h = await open(`${HEAD}${PAGE}`, "Database");
    await userEvent.click(screen.getByRole("button", { name: "עברית" }));
    await userEvent.dblClick(block("Text: Welcome").querySelector("[data-edit='text']") as HTMLElement);
    const box = await screen.findByRole("textbox", { name: "Edit text: Text: Welcome" });
    await userEvent.clear(box);
    await userEvent.type(box, "שלום{Enter}");
    await waitFor(() => expect(h.text()).toContain("- text: שלום"), wait);
    expect(h.text()).not.toContain("texts:");
  });
});

describe("D3 and D4: footer button actions and side", () => {
  async function custom() {
    const h = await open(HEAD, "Ready to install");
    await userEvent.click(tool("Button"));
    await waitFor(() => expect(h.text()).toMatch(/- id: help/), wait);
    return h;
  }

  it("writes no empty action: the field says it is required, the button stays on the canvas and keeps what it did", async () => {
    const h = await custom();
    await userEvent.selectOptions(within(props()).getByRole("combobox", { name: "Action" }), "run");
    await waitFor(() => expect(within(props()).getByText("Program is required.")).toBeInTheDocument());
    expect(within(props()).getAllByText(/is required/)).toHaveLength(1);
    expect(h.text()).not.toMatch(/run:/);
    expect(h.text()).toMatch(/open: "?https:\/\/example.com"?/);
    expect(footerButtons().map((b) => b.getAttribute("data-button-id"))).toContain("help");
    // No problem for the document: it is still valid.
    expect(h.store.getState().problems.filter((p) => p.severity === "error")).toEqual([]);
    await userEvent.type(within(props()).getByRole("textbox", { name: /^Program/ }), "setup.exe");
    fireEvent.blur(within(props()).getByRole("textbox", { name: /^Program/ }));
    await waitFor(() => expect(h.text()).toMatch(/action:\n\s+run: setup.exe/), wait);
    expect(h.text()).not.toContain("open:");
    // The same for copy.
    await userEvent.selectOptions(within(props()).getByRole("combobox", { name: "Action" }), "copy");
    await waitFor(() => expect(within(props()).getByText("Text to copy is required.")).toBeInTheDocument());
    expect(h.text()).not.toMatch(/copy:/);
    expect(h.text()).toMatch(/run: setup.exe/);
  });

  it("does not write an emptied required value either", async () => {
    const h = await custom();
    const url = within(props()).getByRole("textbox", { name: /^Address/ });
    await userEvent.clear(url);
    fireEvent.blur(url);
    await waitFor(() => expect(within(props()).getByText("Address is required.")).toBeInTheDocument());
    expect(h.text()).toMatch(/open: "?https:\/\/example.com"?/);
  });

  it("shows the side as the plain words with no duplicate, and writes start only when it is not the end", async () => {
    const h = await custom();
    const side = within(props()).getByRole("combobox", { name: "Side" }) as HTMLSelectElement;
    expect(Array.from(side.options).map((o) => o.textContent)).toEqual(["Start of the footer", "End of the footer"]);
    expect(side).toHaveDisplayValue("End of the footer");
    await userEvent.selectOptions(side, "start");
    await waitFor(() => expect(h.text()).toMatch(/side: start/), wait);
    await userEvent.selectOptions(side, "end");
    await waitFor(() => expect(h.text()).not.toMatch(/side:/), wait);
  });
});

describe("D5: focus and announcements", () => {
  it("moves the focus to the next block after a delete, and to the screen when nothing is left", async () => {
    const h = await open(`${HEAD}${PAGE}`, "Database");
    await userEvent.click(block("Field: Server"));
    await userEvent.keyboard("{Delete}");
    await waitFor(() => expect(h.text()).not.toContain("DB_SERVER"), wait);
    await waitFor(() => expect(block("Space: Small")).toHaveFocus());
    expect(document.activeElement).not.toBe(document.body);
    // The last block takes the previous one.
    await userEvent.keyboard("{Delete}");
    await waitFor(() => expect(block("Text: Welcome")).toHaveFocus());
  });

  it("says where the block is on every step of a keyboard drag", async () => {
    await open(`${HEAD}${PAGE}`, "Database");
    block("Text: Welcome").focus();
    await userEvent.keyboard(" ");
    await waitFor(() => expect(live()).toMatch(/Picked up/i));
    const picked = live();
    await userEvent.keyboard("{ArrowDown}");
    // The message is replaced by the position (or by "nothing takes it here" where the window has no layout).
    await waitFor(() => expect(live()).not.toBe(picked));
    expect(live()).not.toBe("");
    await userEvent.keyboard("{Escape}");
  });
});

describe("D6: the history and the selection survive a switch to the YAML view", () => {
  it("keeps Undo and the selected block, and drops them when the text was changed outside", async () => {
    const h = await open(`${HEAD}${PAGE}`, "Database");
    await userEvent.click(tool("Heading"));
    await waitFor(() => expect(h.text()).toContain("New heading"), wait);
    await waitFor(() => expect(screen.getByRole("button", { name: "Undo" })).not.toHaveAttribute("disabled"));
    await userEvent.click(screen.getByRole("tab", { name: "YAML" }));
    await waitFor(() => expect(document.querySelector("[data-designer]")).toBeNull());
    await userEvent.click(screen.getByRole("tab", { name: "Visual" }));
    await waitFor(() => expect(document.querySelector("[data-designer]")).not.toBeNull());
    await waitFor(() => expect(within(strip()).getByRole("button", { name: "Database" })).toHaveAttribute("aria-current", "step"));
    expect(screen.getByRole("button", { name: "Undo" })).not.toHaveAttribute("disabled");
    expect(block("Text: New heading")).toHaveAttribute("aria-current", "true");
    await userEvent.click(screen.getByRole("button", { name: "Undo" }));
    await waitFor(() => expect(h.text()).not.toContain("New heading"), wait);
    // A change of the text while the designer was away starts a new history.
    await userEvent.click(screen.getByRole("tab", { name: "YAML" }));
    await act(async () => h.store.edit((d) => d.set(["product", "manufacturer"], "Other")));
    await userEvent.click(screen.getByRole("tab", { name: "Visual" }));
    await waitFor(() => expect(document.querySelector("[data-designer]")).not.toBeNull());
    expect(screen.getByRole("button", { name: "Undo" })).toHaveAttribute("disabled");
  });
});

describe("D7: footer buttons by drag", () => {
  const rect = (el: Element, l: number, r: number) => ((el as HTMLElement).getBoundingClientRect = () => ({ left: l, right: r, top: 0, bottom: 40, width: r - l, height: 40, x: l, y: 0, toJSON: () => ({}) }) as DOMRect);
  const mouse = (type: string, x: number, target: Window | Element = window, y = 20) => fireEvent(target, new MouseEvent(type, { bubbles: true, button: 0, clientX: x, clientY: y }));

  it("adds a button of its own where the toolbox Button is dropped on the footer, on the start side", async () => {
    const h = await open(HEAD, "Ready to install");
    const footer = document.querySelector("[data-replica-footer]") as HTMLElement;
    rect(footer, 0, 600);
    footerButtons().forEach((b, i) => rect(b, 300 + i * 100, 390 + i * 100));
    const t = tool("Button");
    mouse("pointerdown", 10, t);
    mouse("pointermove", 100);
    mouse("pointermove", 40);
    expect(document.querySelector("[data-footer-drop]")).not.toBeNull();
    mouse("pointerup", 40);
    await waitFor(() => expect(h.text()).toMatch(/buttons:\n\s+- id: help\n\s+text: Help\n\s+action:\n\s+open: "?https:\/\/example.com"?\n\s+side: start\n\s+- button: back/), wait);
    expect(document.querySelector("[data-footer-drop]")).toBeNull();
  });

  it("says where to drop when the button is dropped away from the footer, and adds nothing", async () => {
    const h = await open(HEAD, "Ready to install");
    const footer = document.querySelector("[data-replica-footer]") as HTMLElement;
    rect(footer, 0, 600);
    const t = tool("Button");
    mouse("pointerdown", 10, t);
    mouse("pointermove", 100, window, 300);
    mouse("pointerup", 100, window, 300);
    await waitFor(() => expect(live()).toMatch(/Drop the button on the footer/));
    expect(h.text()).toBe(HEAD);
  });

  it("moves a custom button to the other side of the footer, which changes its side", async () => {
    const h = await open(HEAD, "Ready to install");
    await userEvent.click(tool("Button"));
    await waitFor(() => expect(h.text()).toMatch(/- id: help/), wait);
    const footer = document.querySelector("[data-replica-footer]") as HTMLElement;
    rect(footer, 0, 600);
    await waitFor(() => expect(footerButtons().map((b) => b.getAttribute("data-button-id") ?? b.getAttribute("data-button-path"))).toContain("help"));
    footerButtons().forEach((b, i) => rect(b, 200 + i * 100, 290 + i * 100));
    const help = footerButtons().find((b) => b.getAttribute("data-button-id") === "help")!;
    mouse("pointerdown", 500, help);
    mouse("pointermove", 400);
    mouse("pointermove", 30);
    mouse("pointerup", 30);
    await waitFor(() => expect(h.text()).toMatch(/- id: help\n(.*\n)*?\s+side: start/), wait);
  });
});

describe("D9: the designer gets the room", () => {
  it("folds the Problems panel when the page opens, and keeps the panel one click away", async () => {
    const h = await renderStudio({ text: `${HEAD}${PAGE}` });
    expect(h.store.getState().problemsOpen).toBe(true);
    await act(async () => h.store.navigate("experience"));
    await waitFor(() => expect(h.store.getState().problemsOpen).toBe(false));
    expect(screen.getByRole("button", { name: "Show" })).toBeInTheDocument();
  });

  it("puts the toast over the content: it is not in the flow of the strip", async () => {
    await open(BOTH, "Database");
    await userEvent.click(screen.getByRole("button", { name: "עברית" }));
    await userEvent.dblClick(block("Text: Welcome").querySelector("[data-edit='text']") as HTMLElement);
    const box = await screen.findByRole("textbox", { name: "Edit text: Text: Welcome" });
    await userEvent.clear(box);
    await userEvent.type(box, "שלום{Enter}");
    const msg = await screen.findByText("Saved as a Hebrew translation.", { selector: "span" });
    expect(getComputedStyle(msg.parentElement!).position).toBe("absolute");
  });
});

describe("D11: the selection ring", () => {
  it("is a two color ring that does not depend on the theme of the Studio", async () => {
    await open(`${HEAD}${PAGE}`, "Database");
    await userEvent.click(block("Field: Server"));
    const ring = await waitFor(() => {
      const el = document.querySelector("[data-designer-selection]") as HTMLElement;
      expect(el).not.toBeNull();
      return el;
    });
    const css = getComputedStyle(ring);
    expect(css.outlineStyle).toBe("solid");
    expect(css.outlineWidth).toBe("2px");
    expect(css.outlineColor.toLowerCase()).toMatch(/#0b5cad|rgb\(11, 92, 173\)/);
    expect(css.boxShadow.toLowerCase()).toMatch(/#fff|255, 255, 255/);
  });
});

describe("D15: Test UI", () => {
  it("goes to the Installer screens page and opens the real preview of the open screen", async () => {
    const h = await renderStudio({ text: `${HEAD}${PAGE}` });
    expect(h.store.getState().screen).not.toBe("experience");
    await userEvent.click(screen.getByRole("button", { name: "Test UI" }));
    await waitFor(() => expect(h.store.getState().screen).toBe("experience"));
    // A plain query: the role query is slow on the whole Studio.
    await waitFor(() => expect(document.querySelector("[role=dialog]")?.textContent).toContain("Real preview: Welcome"), wait);
  });
});
