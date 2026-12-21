import { act, configure, fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeAll, describe, expect, it } from "vitest";
import { sessionOf } from "../../src/designer/session";
import { axeViolations, renderStudio } from "./helpers";

configure({ asyncUtilTimeout: 15000 });
const wait = { timeout: 15000 };

const YAML = `product:
  name: Acme Agent
  manufacturer: Acme
  version: 1.0.0
  license: LICENSE.md
platform: x64
scope: perMachine
files:
  - publish/
pages:
  - id: database
    title: Database connection
    blocks:
      - text: Where the data lives.
    actions:
      - { on: next, goto: ready }
  - id: extras
    title: Extras
    when: OPTIONAL
    blocks:
      - text: More.
`;

async function openBoard(locale: "en" | "he" = "en") {
  const h = await renderStudio({ text: YAML, locale });
  await act(async () => h.store.navigate("experience"));
  const group = screen.getByRole("group", { name: locale === "he" ? "אופן הצגת המסכים" : "How to show the screens" });
  await userEvent.click(within(group).getByRole("button", { name: locale === "he" ? "לוח" : "Board" }));
  const canvas = await screen.findByRole("region", { name: locale === "he" ? "לוח הזרימה של מסכי ההתקנה" : "Flow board of the installer screens" });
  return { ...h, canvas };
}

const node = (id: string) => document.querySelector<HTMLElement>(`.react-flow__node[data-id="${id}"]`);
const edge = (id: string) => document.querySelector(`.react-flow__edge[data-id="${id}"]`);
const xOf = (id: string) => Number(/translate\((-?[\d.]+)px/.exec(node(id)!.style.transform)![1]);

// jsdom has no layout: give the canvas a size, as a browser would, so the viewport (fit, minimap) has numbers to work with.
beforeAll(() => {
  Object.defineProperty(HTMLElement.prototype, "offsetWidth", { configurable: true, get: () => 1200 });
  Object.defineProperty(HTMLElement.prototype, "offsetHeight", { configurable: true, get: () => 700 });
});

afterEach(() => {
  document.documentElement.dir = "ltr";
});

describe("flow board: the canvas", () => {
  it("has no accessibility violations (axe), in English and in Hebrew", async () => {
    const { canvas } = await openBoard();
    expect(await axeViolations(canvas)).toEqual([]);
    document.documentElement.dir = "rtl";
    const he = await openBoard("he");
    expect(await axeViolations(he.canvas)).toEqual([]);
  });

  it("draws a card for every screen and the install-time lane under them", async () => {
    await openBoard();
    for (const key of ["welcome", "license", "folder", "custom:0", "custom:1", "ready", "progress", "finish", "maint", "fail", "cancel"]) expect(node(key), key).not.toBeNull();
    expect(node("work")).not.toBeNull();
    expect(node("features")).toBeNull();
  });

  it("draws the arrows: Next, skip, the results, repair and the jump", async () => {
    await openBoard();
    for (const id of ["next:welcome>license", "next:folder>custom:0", "next:custom:1>ready", "skip:custom:0>ready", "result:progress>finish:ok", "result:progress>fail:fail", "repair:maint>progress", "goto:custom:0>ready:next"]) {
      await waitFor(() => expect(edge(id), id).not.toBeNull(), wait);
    }
    expect(screen.getByText("Skipped when OPTIONAL")).toBeInTheDocument();
    expect(screen.getByText("Repair or remove")).toBeInTheDocument();
    expect(screen.getByText("On Next")).toBeInTheDocument();
  });

  it("removes a jump from the document and brings it back with Undo", async () => {
    const h = await openBoard();
    expect(h.text()).toContain("goto: ready");
    await userEvent.click(await screen.findByRole("button", { name: "Remove this jump" }));
    await waitFor(() => expect(h.text()).not.toContain("goto: ready"), wait);
    expect(screen.getByText("Removed the jump from Database connection to Ready to install.")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Undo" }));
    await waitFor(() => expect(h.text()).toContain("goto: ready"), wait);
  });

  it("inserts a page where the plus of an arrow is, and selects it", async () => {
    const h = await openBoard();
    const plus = await waitFor(() => {
      const b = document.querySelector<HTMLElement>('[data-add-at="1"]');
      expect(b).not.toBeNull();
      return b!;
    }, wait);
    await userEvent.click(plus);
    await waitFor(() => expect(h.text()).toContain("title: New page"), wait);
    const text = h.text();
    expect(text.indexOf("Database connection")).toBeLessThan(text.indexOf("New page"));
    expect(text.indexOf("New page")).toBeLessThan(text.indexOf("title: Extras"));
    await waitFor(() => expect(node("custom:2")).not.toBeNull(), wait);
    await waitFor(() => expect(node("custom:1")!.classList.contains("selected")).toBe(true), wait);
  });

  it("adds a page at the end from the toolbar", async () => {
    const h = await openBoard();
    await userEvent.click(screen.getByRole("button", { name: "Add a page" }));
    await waitFor(() => expect(h.text()).toContain("title: New page"), wait);
    expect(h.text().indexOf("title: Extras")).toBeLessThan(h.text().indexOf("title: New page"));
  });

  it("deletes the selected page of your own with Delete, with a message to undo", async () => {
    const h = await openBoard();
    fireEvent.click(node("custom:1")!);
    await waitFor(() => expect(node("custom:1")!.classList.contains("selected")).toBe(true), wait);
    fireEvent.keyDown(document.body, { key: "Delete", code: "Delete" });
    await waitFor(() => expect(h.text()).not.toContain("title: Extras"), wait);
    expect(screen.getByText("Deleted the screen Extras.")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Undo" }));
    await waitFor(() => expect(h.text()).toContain("title: Extras"), wait);
  });

  it("opens a screen in the designer on double click and leaves the board", async () => {
    const h = await openBoard();
    fireEvent.doubleClick(node("custom:0")!);
    expect(await screen.findByRole("toolbar", { name: "Screens of the installer" })).toBeInTheDocument();
    expect(sessionOf(h.store).step).toBe("custom:0");
    expect(sessionOf(h.store).boardMode).toBe("strip");
  });

  it("remembers the mode while the document is open", async () => {
    const h = await openBoard();
    expect(sessionOf(h.store).boardMode).toBe("board");
    await act(async () => h.store.navigate("product"));
    await act(async () => h.store.navigate("experience"));
    expect(await screen.findByRole("region", { name: "Flow board of the installer screens" })).toBeInTheDocument();
    expect(screen.queryByRole("toolbar", { name: "Screens of the installer" })).toBeNull();
  });

  it("shows both flows stacked, each card still mapping to its screen", async () => {
    const h = await openBoard();
    await userEvent.click(screen.getByRole("button", { name: "Both" }));
    await waitFor(() => expect(node("install|welcome")).not.toBeNull(), wait);
    expect(node("upgrade|welcome")).not.toBeNull();
    expect(document.querySelectorAll(".react-flow__node-lane")).toHaveLength(2);
    expect(sessionOf(h.store).boardView).toBe("both");
    fireEvent.doubleClick(node("upgrade|license")!);
    expect(await screen.findByRole("toolbar", { name: "Screens of the installer" })).toBeInTheDocument();
    expect(sessionOf(h.store).step).toBe("license");
    expect(sessionOf(h.store).flowView).toBe("upgrade");
  });

  it("keeps the cards left to right in a left to right page", async () => {
    await openBoard();
    await waitFor(() => expect(xOf("welcome")).toBeLessThan(xOf("license")), wait);
  });

  it("mirrors the order of the cards right to left", async () => {
    await openBoard("he");
    expect(document.documentElement.dir).toBe("rtl");
    await waitFor(() => expect(xOf("welcome")).toBeGreaterThan(xOf("license")), wait);
  });

  it("names the board and its zoom controls for a screen reader", async () => {
    const { canvas } = await openBoard();
    expect(within(canvas).getByRole("button", { name: "Zoom in" })).toBeInTheDocument();
    expect(within(canvas).getByRole("button", { name: "Zoom out" })).toBeInTheDocument();
    expect(within(canvas).getByRole("button", { name: "Fit the whole board" })).toBeInTheDocument();
  });
});
