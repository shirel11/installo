import { act, fireEvent, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { renderStudio } from "./helpers";

const broken = vi.hoisted(() => ({ now: false }));
vi.mock("../../src/screens/ProductScreen", () => ({
  ProductScreen: () => {
    if (broken.now) throw new Error("boom");
    return <p>product body</p>;
  },
}));

describe("error boundary", () => {
  it("keeps the editor when a screen throws, and reloads the view", async () => {
    const log = vi.spyOn(console, "error").mockImplementation(() => {});
    broken.now = true;
    const h = await renderStudio();
    expect(screen.getByRole("alert").textContent).toContain("This view could not be shown");
    expect(screen.getByRole("main")).toBeTruthy();

    broken.now = false;
    fireEvent.click(screen.getByRole("button", { name: "Reload view" }));
    expect(screen.getByText("product body")).toBeTruthy();

    // Another page recovers on its own.
    broken.now = true;
    await act(async () => h.store.navigate("files"));
    await act(async () => h.store.navigate("product"));
    expect(screen.getByRole("alert")).toBeTruthy();
    await act(async () => h.store.navigate("files"));
    expect(screen.queryByRole("alert")).toBeNull();
    log.mockRestore();
  });
});
