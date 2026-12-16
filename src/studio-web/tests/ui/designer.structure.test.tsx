// The structure of a screen made obvious: the outline of its parts, the built-in text parts bound to their translation keys, one vertical flow for
// the built-in parts and the added blocks, and the way a plain text becomes a translation key.
import { act, configure, fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { renderStudio } from "./helpers";

const HEAD = `product:
  name: Acme Agent
  manufacturer: Acme Ltd
  version: 1.0.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
files:
  - publish/
`;
configure({ asyncUtilTimeout: 15000 });
const wait = { timeout: 15000 };
const strip = () => screen.getByRole("toolbar", { name: /Screens of the installer/ });
const props = () => document.querySelector("[data-designer-props]") as HTMLElement;
const outline = () => document.querySelector("[data-designer-outline]") as HTMLElement;
const row = (key: string) => document.querySelector(`[data-outline="${key}"]`) as HTMLElement;
const main = (key: string) => row(key).querySelector("[data-outline-main]") as HTMLElement;
const docOf = (h: { text: () => string }) => new YamlDoc(h.text());

async function open(text: string, step: string) {
  const h = await renderStudio({ text });
  await act(async () => h.store.navigate("experience"));
  await act(async () => h.store.setAdvanced(false));
  await userEvent.click(within(strip()).getByRole("button", { name: step }));
  await waitFor(() => expect(within(strip()).getByRole("button", { name: step })).toHaveAttribute("aria-current", "step"), wait);
  return h;
}

describe("the outline of a screen", () => {
  it("lists the built-in parts and the own blocks in the order of the screen, with the footer buttons", async () => {
    await open(`${HEAD}ui:\n  screens:\n    welcome:\n      blocks:\n        - text: First\n        - field: { id: OPT, label: Option, type: checkbox }\n`, "Welcome");
    const keys = Array.from(outline().querySelectorAll("[data-outline]")).map((e) => e.getAttribute("data-outline"));
    // The hero is four parts of the flow (a list that names none of them gets all four first), so they are rows in the list, then the person's own blocks.
    const w = (i: number) => `ui.screens.welcome.blocks.${i}`;
    expect(keys).toEqual([w(0), w(1), w(2), w(3), w(4), w(5), "builtin:manufacturer", "footer", "ui.screens.welcome.buttons.0", "ui.screens.welcome.buttons.1"]);
    expect(row(w(0)).textContent).toContain("Built-in part: Logo");
    // The manufacturer line carries the lock; the hero parts and own blocks do not.
    expect(within(row("builtin:manufacturer")).getByLabelText("Built-in, fixed place")).toBeInTheDocument();
    expect(within(row(w(1))).queryByLabelText("Built-in, fixed place")).toBeNull();
    expect(within(row(w(4))).queryByLabelText("Built-in, fixed place")).toBeNull();
  });

  it("selects the same element as the canvas, in both directions", async () => {
    await open(`${HEAD}ui:\n  screens:\n    welcome:\n      blocks:\n        - text: First\n`, "Welcome");
    await userEvent.click(main("ui.screens.welcome.blocks.2"));
    expect(within(props()).getByText("Eui.WelcomeText")).toBeInTheDocument();
    expect(main("ui.screens.welcome.blocks.2")).toHaveAttribute("aria-current", "true");
    // A click on the hint line of the canvas selects the hint row.
    await userEvent.click(document.querySelector("[data-block-part='hint']") as HTMLElement);
    expect(main("ui.screens.welcome.blocks.3")).toHaveAttribute("aria-current", "true");
    expect(within(props()).getByText("Eui.WelcomeHint")).toBeInTheDocument();
    // An own block: row and canvas element are the same selection.
    await userEvent.click(main("ui.screens.welcome.blocks.4"));
    expect(document.querySelector("[data-block-path='ui.screens.welcome.blocks.4']")).toHaveAttribute("aria-current", "true");
  });

  it("reorders an own block by dragging a row, and with the arrows; a built-in row takes the block to the start", async () => {
    const h = await open(`${HEAD}ui:\n  screens:\n    welcome:\n      blocks:\n        - text: One\n        - text: Two\n        - text: Three\n`, "Welcome");
    // Rows 0 to 3 are the hero parts the list gets first; the three texts are rows 4, 5 and 6. The list in the document holds the parts once it was changed.
    const texts = () => (docOf(h).get(["ui", "screens", "welcome", "blocks"]) as { text?: string }[]).filter((b) => b.text).map((b) => b.text);
    const order = () => (docOf(h).get(["ui", "screens", "welcome", "blocks"]) as { text?: string; part?: string }[]).map((b) => b.text ?? b.part);
    const dt = { setData: () => undefined, effectAllowed: "", dropEffect: "" };
    const rect = { top: 0, height: 20, bottom: 20, left: 0, right: 100, width: 100, x: 0, y: 0, toJSON: () => ({}) };
    const drag = (from: string, to: string, clientY: number) => {
      const target = row(to);
      target.getBoundingClientRect = () => rect as DOMRect;
      fireEvent.dragStart(row(from), { dataTransfer: dt });
      fireEvent.dragOver(target, { dataTransfer: dt, clientY });
      fireEvent.drop(target, { dataTransfer: dt, clientY });
    };
    // Row 6 ("Three") dropped on the upper half of row 4 ("One"): the four hero parts are written in front of the list, the order of the texts changes.
    drag("ui.screens.welcome.blocks.6", "ui.screens.welcome.blocks.4", 2);
    await waitFor(() => expect(texts()).toEqual(["Three", "One", "Two"]), wait);
    expect(order().slice(0, 4)).toEqual(["logo", "title", "subtitle", "hint"]);
    // The arrows of the selected row.
    await userEvent.click(main("ui.screens.welcome.blocks.4"));
    await userEvent.click(within(row("ui.screens.welcome.blocks.4")).getByRole("button", { name: "Move down" }));
    await waitFor(() => expect(texts()).toEqual(["One", "Three", "Two"]), wait);
    // A drop on the upper half of the title row puts the block between the logo and the title.
    drag("ui.screens.welcome.blocks.6", "ui.screens.welcome.blocks.1", 2);
    await waitFor(() => expect(order()).toEqual(["logo", "Two", "title", "subtitle", "hint", "One", "Three"]), wait);
  });

  it("the screen properties of Welcome list the removed hero lines and add one back", async () => {
    const h = await open(`${HEAD}ui:\n  screens:\n    welcome:\n      blocks:\n        - part: title\n        - part: subtitle\n`, "Welcome");
    const removed = document.querySelector("[data-welcome-removed]") as HTMLElement;
    expect(within(removed).getAllByRole("button").map((b) => b.textContent)).toEqual(["Logo", "Hint line"]);
    await userEvent.click(within(removed).getByRole("button", { name: "Logo" }));
    await waitFor(() => expect((docOf(h).get(["ui", "screens", "welcome", "blocks"]) as { part: string }[]).map((b) => b.part)).toContain("logo"), wait);
  });

  it("moves and removes the hero parts themselves, keeps the last one, and the toolbox and the screen properties add a removed one back", async () => {
    const h = await open(HEAD, "Welcome");
    const parts = () => ((docOf(h).get(["ui", "screens", "welcome", "blocks"]) as { part?: string }[] | undefined) ?? []).map((b) => b.part);
    // Move the hint up one place: the default layout is written first, then the hint goes before the subtitle.
    await userEvent.click(main("ui.screens.welcome.blocks.3"));
    await userEvent.click(within(row("ui.screens.welcome.blocks.3")).getByRole("button", { name: "Move up" }));
    await waitFor(() => expect(parts()).toEqual(["logo", "title", "hint", "subtitle", "upgradeNotice"]), wait);
    // Remove the logo, the title and the upgrade notice.
    for (const name of ["Built-in part: Logo", "Built-in part: Title", "Built-in part: Upgrade notice"]) {
      await userEvent.click(within(outline()).getByRole("button", { name: new RegExp(name) }));
      await userEvent.click(within(props()).getByRole("button", { name: "Delete" }));
    }
    await waitFor(() => expect(parts()).toEqual(["hint", "subtitle"]), wait);
    // The screen properties and the toolbox offer the removed lines again.
    expect(document.querySelector("[data-tool='part-logo']")).not.toBeNull();
    expect(document.querySelector("[data-tool='part-title']")).not.toBeNull();
    await userEvent.click(document.querySelector("[data-tool='part-logo']") as HTMLElement);
    await waitFor(() => expect(parts().includes("logo")).toBe(true), wait);
    // The last of the four cannot be deleted: a list that names none shows all of them.
    for (const k of ["subtitle", "hint"]) {
      await userEvent.click(within(outline()).getByRole("button", { name: new RegExp("Built-in part: " + (k === "hint" ? "Hint line" : "Subtitle")) }));
      await userEvent.click(within(props()).getByRole("button", { name: "Delete" }));
    }
    await waitFor(() => expect(parts().filter((p) => ["logo", "title", "subtitle", "hint"].includes(p!))).toEqual(["logo"]), wait);
    await userEvent.click(within(outline()).getByRole("button", { name: /Built-in part: Logo/ }));
    expect(within(props()).getByRole("button", { name: "Delete" })).toHaveAttribute("aria-disabled", "true");
  });
});

describe("built-in texts are bound to their translation keys", () => {
  it("shows the key, the defaults of both languages, the placeholders and how the text reads", async () => {
    await open(HEAD, "Welcome");
    await userEvent.click(main("ui.screens.welcome.blocks.1"));
    const p = within(props());
    expect(p.getByText("Eui.WelcomeTitle")).toBeInTheDocument();
    expect(p.getByText("Built-in text")).toBeInTheDocument();
    expect(document.querySelector("[data-bound-default='en']")!.textContent).toBe("Welcome to %PRODUCT% Setup");
    expect(document.querySelector("[data-bound-default='he']")!.textContent).toContain("ברוכים הבאים להתקנת");
    expect(document.querySelector("[data-bound-preview]")!.textContent).toBe("Welcome to Acme Agent Setup");
    // The placeholders of the default text are marked.
    expect(p.getAllByText(/Used by the default text/)).toHaveLength(1);
    // The hint line is bound to its key too, and %NEXT% is explained.
    await userEvent.click(main("ui.screens.welcome.blocks.3"));
    expect(p.getByText("Eui.WelcomeHint")).toBeInTheDocument();
    expect(document.querySelector("[data-bound-preview]")!.textContent).toBe("Click Next to continue.");
    expect(p.getByText(/Name of the forward button of this screen/)).toBeInTheDocument();
  });

  it("editing the text writes the override of the canvas language, shows Modified, and Reset to default takes it away", async () => {
    const h = await open(HEAD, "Welcome");
    await userEvent.click(main("ui.screens.welcome.blocks.1"));
    const box = within(props()).getByRole("textbox", { name: "Screen title" });
    await userEvent.type(box, "Hello %PRODUCT%");
    fireEvent.blur(box);
    await waitFor(() => expect(docOf(h).get(["ui", "strings", "en", "Eui.WelcomeTitle"])).toBe("Hello %PRODUCT%"), wait);
    expect(docOf(h).get(["ui", "screens", "welcome", "title"])).toBeUndefined();
    await waitFor(() => expect(document.querySelector("[data-bound-state]")).toHaveAttribute("data-bound-state", "modified"), wait);
    expect(within(props()).getByText("Modified")).toBeInTheDocument();
    expect(document.querySelector("[data-edit='title']")!.textContent).toBe("Hello Acme Agent");
    expect(document.querySelector("[data-bound-note]")!.textContent).toContain("ui.strings.en.Eui.WelcomeTitle");
    await userEvent.click(within(props()).getByRole("button", { name: "Reset to default" }));
    await waitFor(() => expect(docOf(h).get(["ui", "strings", "en", "Eui.WelcomeTitle"])).toBeUndefined(), wait);
    expect(document.querySelector("[data-edit='title']")!.textContent).toBe("Welcome to Acme Agent Setup");
  });

  it("an edit of the title on the canvas edits the key override, not the screen title", async () => {
    const h = await open(HEAD, "Welcome");
    await userEvent.dblClick(document.querySelector("[data-edit='title']") as HTMLElement);
    const box = await screen.findByRole("textbox", { name: "Edit text: Screen title" });
    await userEvent.clear(box);
    await userEvent.type(box, "Hi{Enter}");
    await waitFor(() => expect(docOf(h).get(["ui", "strings", "en", "Eui.WelcomeTitle"])).toBe("Hi"), wait);
    expect(docOf(h).get(["ui", "screens", "welcome", "title"])).toBeUndefined();
  });

  it("the Insert placeholder menu adds a placeholder to the text", async () => {
    const h = await open(HEAD, "Welcome");
    await userEvent.click(main("ui.screens.welcome.blocks.1"));
    await userEvent.click(within(props()).getByRole("button", { name: "Insert placeholder" }));
    await userEvent.click(await screen.findByRole("menuitem", { name: /%VERSION%/ }));
    await waitFor(() => expect(docOf(h).get(["ui", "strings", "en", "Eui.WelcomeTitle"])).toBe("Welcome to %PRODUCT% Setup%VERSION%"), wait);
    expect(document.querySelector("[data-bound-preview]")!.textContent).toBe("Welcome to Acme Agent Setup1.0.0");
  });

  it("a screen with a title of its own says so and can go back to the built-in text", async () => {
    const h = await open(`${HEAD}ui:\n  screens:\n    welcome:\n      title: My own title\n`, "Welcome");
    await userEvent.click(main("ui.screens.welcome.blocks.1"));
    expect(document.querySelector("[data-bound-replaced]")!.textContent).toContain("My own title");
    await userEvent.click(within(props()).getByRole("button", { name: "Use the built-in text" }));
    await waitFor(() => expect(docOf(h).get(["ui", "screens", "welcome", "title"])).toBeUndefined(), wait);
  });

  it("Open in Translations goes to the Translations page with the key as the focus", async () => {
    const h = await open(HEAD, "Welcome");
    await userEvent.click(main("ui.screens.welcome.blocks.1"));
    await userEvent.click(within(props()).getByRole("button", { name: "Open in Translations" }));
    await waitFor(() => expect(h.store.getState().page).toBe("texts"), wait);
    expect(h.store.getState().focusPath).toEqual(["ui", "strings", "en", "Eui.WelcomeTitle"]);
  });

  it("the texts of a part (the summary captions) are bound too", async () => {
    await open(HEAD, "Ready to install");
    await userEvent.click(document.querySelector("[data-block-part='summary']") as HTMLElement);
    for (const key of ["Eui.ReadyProduct", "Eui.ReadyFolder", "Eui.ReadyAdmin"]) expect(within(props()).getByText(key)).toBeInTheDocument();
  });

  it("the Hebrew canvas edits the Hebrew override", async () => {
    const h = await open(`${HEAD}ui:\n  languages: [en, he]\n`, "Welcome");
    await userEvent.click(screen.getByRole("button", { name: "עברית" }));
    await userEvent.click(main("ui.screens.welcome.blocks.1"));
    const box = within(props()).getByRole("textbox", { name: "Screen title" });
    expect(box).toHaveAttribute("dir", "rtl");
    await userEvent.type(box, "שלום{Enter}");
    await waitFor(() => expect(docOf(h).get(["ui", "strings", "he", "Eui.WelcomeTitle"])).toBe("שלום"), wait);
    expect(document.querySelector("[data-bound-note]")!.textContent).toContain("ui.strings.he.Eui.WelcomeTitle");
  });
});

describe("one vertical flow: built-in parts and added blocks", () => {
  const screens: [string, string][] = [
    ["Welcome", "welcome"],
    ["Install folder", "folder"],
    ["Ready to install", "ready"],
    ["Finished", "finish"],
  ];
  for (const [step, name] of screens) {
    it(`${step}: added elements sit in the block area in the order of the list, under the built-in parts`, async () => {
      const raw = `${HEAD}ui:\n  screens:\n    ${name}:\n      blocks:\n        - text: One\n        - field: { id: OPT, label: Option, type: checkbox }\n        - text: Two\n`;
      await open(raw, step);
      const host = document.querySelector("[data-replica-host]") as HTMLElement;
      const own = Array.from(host.querySelectorAll("[data-block-path]")).map((e) => e.getAttribute("data-block-path"));
      // On the welcome screen the four hero parts come first, in the same list.
      const first = name === "welcome" ? 4 : 0;
      expect(own.filter((k) => k!.startsWith(`ui.screens.${name}.blocks.`)).slice(first, first + 3)).toEqual([0, 1, 2].map((i) => `ui.screens.${name}.blocks.${first + i}`));
      // The window's own parts (the title and the subtitle of the other screens, the manufacturer line) are outside the block area, never inside it.
      expect(host.querySelector("[data-builtin]")).toBeNull();
      // Nothing in the window is positioned at a fixed top inside the block area.
      for (const e of Array.from(host.querySelectorAll<HTMLElement>("[data-block-path]"))) expect(e.style.position).not.toBe("absolute");
    });
  }

  it("Welcome: the hero parts and the added blocks are one list in the same column as the manufacturer line", async () => {
    await open(`${HEAD}ui:\n  screens:\n    welcome:\n      blocks:\n        - text: One\n`, "Welcome");
    const flow = document.querySelector("[data-replica-flow]") as HTMLElement;
    const host = flow.querySelector("[data-replica-host]") as HTMLElement;
    expect(Array.from(host.querySelectorAll("[data-block-path]")).map((e) => e.getAttribute("data-block-part") ?? e.getAttribute("data-block-kind"))).toEqual(["logo", "title", "subtitle", "hint", "text"]);
    expect(flow.querySelector("[data-builtin='manufacturer']")?.parentElement).toBe(flow);
  });
});

describe("literal texts and translation keys", () => {
  const BLOCK = `${HEAD}ui:\n  screens:\n    welcome:\n      blocks:\n        - text: Plain words\n`;

  it("a project with one language offers the key without a warning", async () => {
    await open(BLOCK, "Welcome");
    await userEvent.click(document.querySelector("[data-block-path='ui.screens.welcome.blocks.4']") as HTMLElement);
    const note = within(props()).getByRole("button", { name: "Turn into a translation key" }).closest("[data-translate-note]") as HTMLElement;
    expect(note).not.toHaveAttribute("data-literal-warning");
  });

  it("with two languages a literal gets a quiet warning, and one click makes it a text key", async () => {
    const h = await open(`${BLOCK}  languages: [en, he]\n`, "Welcome");
    await userEvent.click(document.querySelector("[data-block-path='ui.screens.welcome.blocks.4']") as HTMLElement);
    const warn = within(props()).getByText("Not translated: this text is the same in every language.");
    expect(warn.closest("[data-translate-note]")).toHaveAttribute("data-literal-warning");
    await userEvent.click(within(props()).getByRole("button", { name: "Turn into a translation key" }));
    await waitFor(() => expect(String(docOf(h).get(["ui", "screens", "welcome", "blocks", 0, "text"]))).toMatch(/^\$\{text:[a-z0-9_.-]+\}$/), wait);
    const ref = String(docOf(h).get(["ui", "screens", "welcome", "blocks", 0, "text"]));
    const key = /^\$\{text:(.+)\}$/.exec(ref)![1]!;
    expect(docOf(h).get(["texts", key])).toEqual({ en: "Plain words" });
    // A text that is already a key has no note.
    await waitFor(() => expect(within(props()).queryByRole("button", { name: "Turn into a translation key" })).toBeNull(), wait);
  });
});
