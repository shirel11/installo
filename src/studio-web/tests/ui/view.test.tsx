import { act, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it } from "vitest";
import { applyView, readView } from "../../src/theme/view";
import { PROJECT, renderWithStub } from "./rpcStub";

const root = document.documentElement;
afterEach(() => applyView(root, { density: "compact", scale: 100 }));

describe("View: density and UI scale", () => {
  it("is compact at 100% by default and sets no inline style", async () => {
    await renderWithStub(PROJECT(""));
    expect(readView()).toEqual({ density: "compact", scale: 100 });
    expect(root.classList.contains("ui-comfortable")).toBe(false);
    expect(root.classList.contains("ui-scale-90")).toBe(false);
    expect(root.classList.contains("ui-scale-110")).toBe(false);
    expect(root.getAttribute("style") ?? "").not.toMatch(/zoom/);
  });

  it("the View menu changes the scale and the density, saves them and applies classes", async () => {
    const h = await renderWithStub(PROJECT(""));
    await userEvent.click(screen.getByRole("button", { name: "View" }));
    await userEvent.click(await screen.findByRole("menuitemradio", { name: "110%" }));
    await waitFor(() => expect(root.classList.contains("ui-scale-110")).toBe(true));
    expect(JSON.parse(window.localStorage.getItem("installo.view")!)).toEqual({ density: "compact", scale: 110 });
    expect(h.store.getState().view.scale).toBe(110);
    await userEvent.click(screen.getByRole("button", { name: "View" }));
    await userEvent.click(await screen.findByRole("menuitemradio", { name: "90%" }));
    await waitFor(() => expect(root.classList.contains("ui-scale-90")).toBe(true));
    expect(root.classList.contains("ui-scale-110")).toBe(false);
    await userEvent.click(screen.getByRole("button", { name: "View" }));
    await userEvent.click(await screen.findByRole("menuitemradio", { name: "Comfortable" }));
    await waitFor(() => expect(root.classList.contains("ui-comfortable")).toBe(true));
    expect(readView()).toEqual({ density: "comfortable", scale: 90 });
  });

  it("a new session reads the saved setting", async () => {
    window.localStorage.setItem("installo.view", JSON.stringify({ density: "comfortable", scale: 110 }));
    const h = await renderWithStub(PROJECT(""));
    expect(h.store.getState().view).toEqual({ density: "comfortable", scale: 110 });
    expect(root.classList.contains("ui-comfortable")).toBe(true);
    expect(root.classList.contains("ui-scale-110")).toBe(true);
    act(() => applyView(root, { density: "compact", scale: 100 }));
  });

  it("ignores a broken saved value", () => {
    window.localStorage.setItem("installo.view", "{nope");
    expect(readView()).toEqual({ density: "compact", scale: 100 });
    window.localStorage.setItem("installo.view", JSON.stringify({ density: "x", scale: 55 }));
    expect(readView()).toEqual({ density: "compact", scale: 100 });
  });
});
