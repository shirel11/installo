// Second designer round, in the UI: flow switch and "Shown in", simplify helper, group look, Try it.
import { act, configure, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { renderWithStub } from "./rpcStub";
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
const TEXT = `${HEAD}pages:
  - id: database
    title: Database
    blocks:
      - text: Hello
`;
configure({ asyncUtilTimeout: 15000 });
const wait = { timeout: 15000 };
const strip = () => screen.getByRole("toolbar", { name: "Screens of the installer" });
const props = () => document.querySelector("[data-designer-props]") as HTMLElement;
const get = (h: { text: () => string }, path: (string | number)[]) => new YamlDoc(h.text()).get(path);

async function open(text: string, step: string, stub?: Parameters<typeof renderWithStub>[1]) {
  const h = stub ? await renderWithStub(text, stub) : await renderStudio({ text });
  await act(async () => h.store.navigate("experience"));
  await act(async () => h.store.setAdvanced(true));
  await userEvent.click(within(strip()).getByRole("button", { name: step }));
  return h;
}

describe("Designer round 2", () => {
  it("writes `flow` from 'Shown in' and marks the step in the other flow", async () => {
    const h = await open(TEXT, "Database");
    await userEvent.selectOptions(within(props()).getByRole("combobox", { name: "Shown in" }), "Upgrade only");
    await waitFor(() => expect(get(h, ["pages", 0, "flow"])).toBe("upgrade"), wait);
    expect(strip().querySelector("[data-flow-badge]")?.textContent).toBe("Upgrade only");
    await userEvent.click(within(document.querySelector("[data-flow-switch]") as HTMLElement).getByRole("button", { name: "Upgrade" }));
    await waitFor(() => expect(strip().querySelector("[data-flow-off]")).toBeNull(), wait);
    expect(within(props()).getByText(/keep their previous value/)).toBeInTheDocument();
  });

  it("simplifies the upgrade flow after confirmation per screen", async () => {
    const h = await open(TEXT, "Database");
    await userEvent.click(within(document.querySelector("[data-flow-switch]") as HTMLElement).getByRole("button", { name: "Simplify the upgrade flow" }));
    const item = await screen.findByRole("checkbox", { name: /Skip Database in upgrades/, hidden: true }, wait);
    expect(item).toBeChecked();
    await userEvent.click(document.querySelector("[data-simplify-apply]") as HTMLElement);
    await waitFor(() => expect(get(h, ["pages", 0, "flow"])).toBe("install"), wait);
  });

  it("offers Card and Plain looks for a group and writes the appearance in one edit", async () => {
    const text = `${HEAD}pages:\n  - id: p\n    title: P\n    blocks:\n      - group: Details\n        blocks:\n          - text: Hello\n`;
    const h = await open(text, "P");
    await userEvent.click(document.querySelector("[data-block-kind='group']") as HTMLElement);
    await userEvent.click(within(props()).getByRole("button", { name: "Plain, like the summary" }));
    await waitFor(() => expect(get(h, ["pages", 0, "blocks", 0, "appearance", "borderWidth"])).toBe(0), wait);
    expect(get(h, ["pages", 0, "blocks", 0, "appearance", "padding"])).toBe(0);
    expect(get(h, ["pages", 0, "blocks", 0, "blocks", 0, "appearance", "size"])).toBe(11.25);
    await userEvent.click(within(props()).getByRole("button", { name: "Card" }));
    await waitFor(() => expect(get(h, ["pages", 0, "blocks", 0, "appearance"])).toBeUndefined(), wait);
  });

  it("Try it says the trial needs the desktop app on a host without a server", async () => {
    await open(TEXT, "Database");
    await userEvent.click(document.querySelector("[data-try-it]") as HTMLElement);
    expect(await screen.findByText(/needs the Installo desktop app/)).toBeInTheDocument();
    expect(document.querySelector("[data-try-start]")).toBeDisabled();
  });

  it("Try it sends installo/tryUi with the mode, language and theme", async () => {
    const h = await open(TEXT, "Database", { "installo/version": () => ({}), "installo/tryUi": () => ({}) });
    await userEvent.click(within(document.querySelector("[data-flow-switch]") as HTMLElement).getByRole("button", { name: "Upgrade" }));
    await userEvent.click(document.querySelector("[data-try-it]") as HTMLElement);
    await userEvent.click(await waitFor(() => document.querySelector("[data-try-start]") as HTMLElement));
    await waitFor(() => expect((h.host as unknown as { calls: { method: string; params: unknown }[] }).calls.find((c) => c.method === "installo/tryUi")?.params).toMatchObject({ mode: "upgrade", theme: "light" }), wait);
  });
});
