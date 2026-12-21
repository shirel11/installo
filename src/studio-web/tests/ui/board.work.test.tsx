// The install-time lane of the flow board: columns, items, dimming per view, opening an item, moving a step (menu and drop) and Hebrew.
import { ReactFlowProvider } from "@xyflow/react";
import { act, cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it } from "vitest";
import { WorkLane, type WorkNode } from "../../src/designer/board/WorkLane";
import { BoardContext, type BoardApi } from "../../src/designer/board/types";
import { applyEdits, composeEdits, YamlDoc } from "../../src/doc/yamlDoc";
import { HostClient } from "../../src/host/client";
import { DevHost } from "../../src/host/devHost";
import { buildBoard, type BoardView } from "../../src/screens/experience/board";
import type { Builder } from "../../src/screens/experience/boardEdits";
import { StudioProvider } from "../../src/state/context";
import { StudioStore } from "../../src/state/store";

afterEach(cleanup);

const HEAD = `product:
  name: A
  manufacturer: M
  version: 1.0.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
files: [a/]
`;
const BODY = `steps:
  - { id: stop, at: beforeFiles, closeApp: app.exe }
  - { id: extra, copy: 'a.txt', to: '[INSTALLFOLDER]' }
  - { id: bye, on: uninstall, delete: 'x.tmp' }
scripts:
  - { run: setup.ps1, when: [install] }
`;

async function mount(view: BoardView = "install", locale: "en" | "he" = "en", yaml = HEAD + BODY) {
  const store = new StudioStore(new HostClient(new DevHost({ text: yaml, locale, theme: "light" })));
  await act(async () => store.start());
  await waitFor(() => expect(store.getState().ready).toBe(true));
  const raw = new YamlDoc(yaml).toJS() as Record<string, unknown>;
  const work = buildBoard(raw, [], view).work;
  const state = { text: yaml, notes: [] as string[] };
  const api: BoardApi = {
    raw,
    rtl: locale === "he",
    select: () => {},
    open: () => {},
    edit: (b: Builder) => {
      const edits = b(new YamlDoc(state.text));
      state.text = applyEdits(state.text, edits);
    },
    notify: (m) => state.notes.push(m),
  };
  const props = { data: { work, view }, id: "work", type: "work" } as unknown as React.ComponentProps<typeof WorkLane>;
  render(
    <StudioProvider store={store}>
      <ReactFlowProvider>
        <BoardContext.Provider value={api}>
          <WorkLane {...props} />
        </BoardContext.Provider>
      </ReactFlowProvider>
    </StudioProvider>,
  );
  return { store, state };
}
const col = (stage: string) => document.querySelector<HTMLElement>(`[data-stage="${stage}"]`)!;
void composeEdits;
type _N = WorkNode;

describe("install-time lane of the flow board", () => {
  it("shows the columns in run order with the items in the right stage and a fixed files card", async () => {
    await mount();
    expect(screen.getByRole("heading", { name: "While setup installs" })).toBeTruthy();
    expect([...document.querySelectorAll("[data-stage]")].map((e) => e.getAttribute("data-stage"))).toEqual(["beforeFiles", "files", "afterFiles", "end", "uninstall"]);
    expect(within(col("beforeFiles")).getAllByRole("listitem")).toHaveLength(1);
    expect(col("afterFiles").querySelectorAll("[data-work]")).toHaveLength(1);
    expect(col("end").querySelector('[data-work="script:0"]')).toBeTruthy();
    expect(col("uninstall").querySelector('[data-work="step:2"]')).toBeTruthy();
    expect(within(col("files")).getByText(/copies your product's files by itself/)).toBeTruthy();
    expect(within(col("files")).queryAllByRole("listitem")).toHaveLength(0);
    expect(within(col("beforeFiles")).queryByRole("button", { name: /Move to/ })).toBeTruthy();
  });

  it("dims what does not run in the upgrade view and says so", async () => {
    await mount("upgrade");
    const extra = col("afterFiles").querySelector<HTMLElement>("[data-work]")!;
    expect(extra.hasAttribute("data-dimmed")).toBe(true);
    expect(extra.textContent).toContain("Not repeated on upgrade");
    expect(col("uninstall").querySelector("[data-dimmed]")).toBeNull();
  });

  it("opens a step on the Install steps page and a script on the Scripts page", async () => {
    const { store } = await mount();
    await userEvent.click(within(col("afterFiles")).getAllByRole("button", { name: /^Open:/ })[0]!);
    expect(store.getState().page).toBe("steps");
    expect(store.getState().focusPath).toEqual(["steps", 1]);
    await userEvent.click(within(col("end")).getByRole("button", { name: /^Open:/ }));
    expect(store.getState().page).toBe("scripts");
    expect(store.getState().focusPath).toEqual(["scripts", 0]);
    await userEvent.click(within(col("end")).getByRole("button", { name: /Add a step to/ }));
    expect(store.getState().page).toBe("steps");
    expect(store.getState().focusPath).toBeUndefined();
  });

  it("moves a step with the Move to menu and by dropping it, and never into the files card", async () => {
    const { state } = await mount();
    await userEvent.click(within(col("afterFiles")).getByRole("button", { name: /^Move to:/ }));
    await userEvent.click(await screen.findByRole("menuitem", { name: "When the product is removed" }));
    expect(state.text).toContain("on: uninstall");
    expect(state.notes).toHaveLength(1);
    expect(screen.queryByRole("menuitem", { name: "Your files are copied" })).toBeNull();
  });

  it("moves a step by dropping it on another column", async () => {
    const { state } = await mount();
    const item = col("beforeFiles").querySelector<HTMLElement>("[data-work]")!;
    expect(item.getAttribute("draggable")).toBe("true");
    fireEvent.dragStart(item, { dataTransfer: { setData: () => {} } });
    fireEvent.dragOver(col("end"), { dataTransfer: {} });
    fireEvent.drop(col("end"), { dataTransfer: {} });
    expect((new YamlDoc(state.text).toJS() as { steps: Array<Record<string, unknown>> }).steps[0]).toMatchObject({ id: "stop", at: "end" });
    // A drop on the fixed files card changes nothing.
    const before = state.text;
    fireEvent.dragStart(col("afterFiles").querySelector("[data-work]")!, { dataTransfer: { setData: () => {} } });
    fireEvent.drop(col("files"), { dataTransfer: {} });
    expect(state.text).toBe(before);
    // A script cannot be dragged.
    expect(col("end").querySelector('[data-work="script:0"]')!.getAttribute("draggable")).toBe("false");
  });

  it("shows an empty hint and renders in Hebrew", async () => {
    await mount("install", "he", HEAD);
    expect(screen.getByRole("heading", { name: "בזמן ההתקנה" })).toBeTruthy();
    expect(within(col("end")).getByText("עדיין אין כאן כלום.")).toBeTruthy();
    expect(within(col("uninstall")).getByRole("heading", { name: "כשהמוצר מוסר" })).toBeTruthy();
  });
});
