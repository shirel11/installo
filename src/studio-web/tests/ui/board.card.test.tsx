// The screen card of the flow board: badges, chips, popovers, the condition edit, "Add a branch", select and open, and Hebrew.
import { ReactFlowProvider } from "@xyflow/react";
import { act, cleanup, configure, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi, type Mock } from "vitest";
import { BoardContext, CARD_H, CARD_W, type BoardApi, type ScreenCardData } from "../../src/designer/board/types";
import { ScreenCard } from "../../src/designer/board/ScreenCard";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { HostClient } from "../../src/host/client";
import { DevHost } from "../../src/host/devHost";
import type { Locale } from "../../src/host/protocol";
import { buildBoard, type BoardScreen } from "../../src/screens/experience/board";
import { StudioProvider, useStudio } from "../../src/state/context";
import { StudioStore } from "../../src/state/store";
import { findSurface } from "./helpers";
import { PROJECT } from "./rpcStub";

configure({ asyncUtilTimeout: 15000 });
afterEach(cleanup);

const TEXT = PROJECT(`pages:
  - id: toolkit
    title: Toolkit
    when: USE_TOOLKIT = "1"
    blocks:
      - field: { id: TOOLKIT_PATH, label: Toolkit folder, type: path, checks: [ { folderExists: true, message: Missing. } ] }
      - link: { id: adv, text: Advanced, url: "https://example.com" }
    actions:
      - { on: next, goto: ready }
      - { on: click, target: adv, open: "https://example.com/adv", when: USE_TOOLKIT }
  - id: plain
    title: Plain
    blocks:
      - text: Hello
checks:
  - { value: "[INSTALLDIR]", freeSpaceMb: 1000, message: Not enough space. }
`);
const SCREENS: BoardScreen[] = [
  { key: "welcome", group: "install" },
  { key: "custom:0", group: "install", page: 0 },
  { key: "custom:1", group: "install", page: 1 },
  { key: "ready", group: "install" },
  { key: "progress", group: "install" },
  { key: "finish", group: "other" },
];
const step = (key: string, extra: Record<string, unknown> = {}) => {
  const page = key.startsWith("custom:") ? Number(key.slice(7)) : undefined;
  return { key, label: key === "custom:0" ? "Toolkit" : key === "custom:1" ? "Plain" : key, group: "install" as const, tip: "", ...(page !== undefined ? { page } : {}), ...extra };
};

interface Spy {
  select: Mock<(key: string) => void>;
  open: Mock<(key: string) => void>;
  notify: Mock<(message: string, onUndo?: () => void) => void>;
}

/** The card of `key`, with the data the canvas would give it, inside the providers the board has. */
async function show(key: string, opts: { extra?: Record<string, unknown>; locale?: Locale; text?: string; selected?: boolean } = {}) {
  const host = new DevHost({ text: opts.text ?? TEXT, locale: opts.locale ?? "en", theme: "light" });
  const store = new StudioStore(new HostClient(host));
  const spy: Spy = { select: vi.fn(), open: vi.fn(), notify: vi.fn() };
  function Card() {
    const s = useStudio();
    const raw = (s.doc.toJS() ?? {}) as Record<string, unknown>;
    const model = buildBoard(raw, SCREENS, "install");
    const api: BoardApi = { raw, rtl: false, select: spy.select, open: spy.open, edit: (b) => store.edit(b), notify: spy.notify };
    const data: ScreenCardData = { step: step(key, opts.extra), branch: model.branches[key], checks: model.checks[key] ?? [], actions: model.actions[key] ?? [], view: "install", selected: opts.selected === true };
    return (
      <BoardContext.Provider value={api}>
        <ScreenCard {...({ id: key, data } as unknown as Parameters<typeof ScreenCard>[0])} />
      </BoardContext.Provider>
    );
  }
  const utils = render(
    <StudioProvider store={store}>
      <ReactFlowProvider>
        <Card />
      </ReactFlowProvider>
    </StudioProvider>,
  );
  await act(async () => store.start());
  await waitFor(() => expect(store.getState().ready).toBe(true));
  // Let the start settle (the host answers about the language server last): a click during that re-render can miss a chip under load.
  await waitFor(() => expect(store.getState().languageServer).not.toBeUndefined());
  await act(async () => new Promise((r) => setTimeout(r, 50)));
  const text = () => store.getState().text;
  return { ...utils, store, spy, text };
}


/**
 * Opens a chip's popover with one synchronous click. userEvent sends pointerdown, focus and click as separate steps; under the load of the
 * whole suite the gaps between them are long enough for the popover to open and close again in jsdom (a real browser does not do this).
 */
async function openPopover(_user: unknown, trigger: () => HTMLElement, name: string): Promise<HTMLElement> {
  fireEvent.click(trigger());
  return findSurface(name);
}

describe("screen card", () => {
  it("fits the card box and shows the label, kind and a picture that is not announced", async () => {
    const { container } = await show("welcome");
    const card = container.querySelector<HTMLElement>("[data-board-card='welcome']")!;
    expect(card).toBeTruthy();
    expect(getComputedStyle(card).boxSizing).toBe("border-box");
    expect(card.className).toBeTruthy();
    expect(CARD_W).toBe(224);
    expect(CARD_H).toBe(196);
    expect(within(card).getByText("welcome")).toBeTruthy();
    const thumb = card.querySelector("[data-board-thumb]")!;
    expect(thumb.getAttribute("aria-hidden")).toBe("true");
    expect(thumb.getAttribute("data-board-thumb")).toBe("replica");
    expect(card.querySelector("[data-replica-root]")).toBeTruthy();
  });

  it("draws a plain tile for the features screen (it has no picture)", async () => {
    const { container } = await show("features", { extra: { external: true } });
    expect(container.querySelector("[data-board-thumb]")!.getAttribute("data-board-thumb")).toBe("tile");
    expect(screen.getByRole("img", { name: "Edited together with the files" })).toBeTruthy();
  });

  it("shows the hidden, locked and off badges", async () => {
    const { container } = await show("license", { extra: { hidden: true, locked: true, tip: "Needed for the license.", off: "Upgrade only" } });
    expect(screen.getByRole("img", { name: "Hidden: this screen is skipped" })).toBeTruthy();
    expect(screen.getByRole("img", { name: "Locked: Needed for the license." })).toBeTruthy();
    expect(container.querySelector("[data-board-badge='off']")!.textContent).toBe("Upgrade only");
  });

  it("selects on click, opens on double click, on the pencil and on Enter", async () => {
    const user = userEvent.setup();
    const { container, spy } = await show("welcome");
    const card = container.querySelector<HTMLElement>("[data-board-card='welcome']")!;
    await user.click(card);
    expect(spy.select).toHaveBeenCalledWith("welcome");
    await user.dblClick(card);
    expect(spy.open).toHaveBeenCalledWith("welcome");
    spy.open.mockClear();
    await user.click(screen.getByRole("button", { name: "Edit screen: welcome" }));
    expect(spy.open).toHaveBeenCalledTimes(1);
    spy.open.mockClear();
    card.focus();
    await user.keyboard("{Enter}");
    expect(spy.open).toHaveBeenCalledWith("welcome");
  });

  it("lists the checks as sentences and links to Install steps", async () => {
    const user = userEvent.setup();
    const { store } = await show("custom:0");
    const pop = await openPopover(user, () => screen.getByRole("button", { name: "Checks that run on Next: 1" }), "Checks when Next is clicked");
    expect(within(pop).getAllByRole("listitem", { hidden: true })).toHaveLength(1);
    const spy = vi.spyOn(store, "navigatePage");
    await user.click(within(pop).getByRole("button", { name: "Edit in Install steps", hidden: true }));
    expect(spy).toHaveBeenCalledWith("steps");
  });

  it("counts the actions, names each in one line and opens the designer", async () => {
    const user = userEvent.setup();
    const { spy } = await show("custom:0");
    const chip = screen.getByRole("button", { name: "Actions of this screen: 2" });
    expect(chip.textContent).toBe("2 actions");
    const pop = await openPopover(user, () => chip, "Actions of this screen");
    const items = within(pop).getAllByRole("listitem", { hidden: true }).map((x) => x.textContent);
    expect(items[0]).toContain("go to ready");
    expect(items[1]).toContain("open https://example.com/adv");
    expect(items[1]).toContain("(if USE_TOOLKIT)");
    await user.click(within(pop).getByRole("button", { name: "Edit actions", hidden: true }));
    expect(spy.open).toHaveBeenCalledWith("custom:0");
  });

  it("shows no chip for a screen without checks, actions or a condition", async () => {
    await show("custom:1");
    expect(screen.queryByRole("button", { name: /Checks that run/ })).toBeNull();
    expect(screen.queryByRole("button", { name: /Actions of this screen/ })).toBeNull();
    expect(screen.queryByRole("button", { name: /Condition of this screen/ })).toBeNull();
  });

  it("edits the condition of a custom page in the document", async () => {
    const user = userEvent.setup();
    const { text } = await show("custom:0");
    const pop = await openPopover(user, () => screen.getByRole("button", { name: /Condition of this screen: USE_TOOLKIT/ }), "Show this screen only when");
    await user.click(within(pop).getByRole("button", { name: /Edit as text/i, hidden: true }));
    const box = within(pop).getByRole("textbox", { hidden: true });
    await user.clear(box);
    await user.type(box, "OTHER_PROP");
    await waitFor(() => expect((new YamlDoc(text()).toJS() as Record<string, any>).pages[0].when).toBe("OTHER_PROP"));
  });

  it("adds a branch: the page gets the condition, a new page gets the opposite", async () => {
    const user = userEvent.setup();
    const { text, spy } = await show("custom:1");
    const pop = await openPopover(user, () => screen.getByRole("button", { name: "Add a branch" }), "Add a branch to this screen");
    const apply = within(pop).getByRole("button", { name: "Add the branch", hidden: true });
    expect((apply as HTMLButtonElement).disabled).toBe(true);
    await user.click(within(pop).getByRole("button", { name: "Add a condition", hidden: true }));
    await user.click(await within(pop).findByRole("button", { name: /Edit as text/i, hidden: true }));
    const box = within(pop).getByRole("textbox", { hidden: true });
    await user.type(box, "Installed");
    await waitFor(() => expect((apply as HTMLButtonElement).disabled).toBe(false));
    await user.click(apply);
    await waitFor(() => {
      const pages = (new YamlDoc(text()).toJS() as Record<string, any>).pages;
      expect(pages).toHaveLength(3);
      expect(pages[1].when).toBe("Installed");
      expect(pages[2].when).toBe("NOT (Installed)");
      expect(pages[2].title).toBe("New page");
    });
    expect(spy.notify).toHaveBeenCalled();
  });

  it("adds a jump from a menu, offering only the screens the installer can jump to, and none on a screen that cannot jump", async () => {
    const { text, spy } = await show("custom:1");
    const user = userEvent.setup();
    await user.click(screen.getByRole("button", { name: "Add a jump from Plain" }));
    const items = (await screen.findAllByRole("menuitem")).map((m) => m.textContent);
    expect(items).toEqual(["Toolkit", "Welcome", "License", "Install folder", "Ready to install"]);
    await user.click(screen.getByRole("menuitem", { name: "Ready to install" }));
    await waitFor(() => expect((new YamlDoc(text()).toJS() as Record<string, any>).pages[1].actions).toEqual([{ on: "next", goto: "ready" }]));
    expect(spy.notify).toHaveBeenCalledWith("Next on Plain now goes to Ready to install");
    cleanup();
    await show("finish");
    expect(screen.queryByRole("button", { name: /^Add a jump/ })).toBeNull();
  });

  it("tells the two sides of a branch Yes and No", async () => {
    const text = TEXT.replace("when: USE_TOOLKIT = \"1\"", "when: Installed").replace("  - id: plain\n    title: Plain\n", "  - id: plain\n    title: Plain\n    when: NOT (Installed)\n");
    await show("custom:0", { text });
    expect(screen.getByRole("button", { name: "Branch, yes side. Shown when Installed" }).textContent).toBe("Yes: Installed");
    expect(screen.queryByRole("button", { name: "Add a branch" })).toBeNull();
    cleanup();
    await show("custom:1", { text });
    expect(screen.getByRole("button", { name: /Branch, no side/ }).textContent).toBe("No: Installed");
  });

  it("renders in Hebrew", async () => {
    await show("custom:0", { locale: "he" });
    expect(screen.getByRole("button", { name: /עריכת המסך/ })).toBeTruthy();
    expect(screen.getByRole("button", { name: "פעולות של המסך: 2" }).textContent).toBe("2 פעולות");
    expect(screen.getByRole("button", { name: "בדיקות שרצות בלחיצה על הבא: 1" }).textContent).toBe("בדיקה אחת");
  });
});
