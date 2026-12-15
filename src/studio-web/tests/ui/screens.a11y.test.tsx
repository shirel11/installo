import { act } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { TOPICS } from "../../src/doc/model";
import { axeViolations, renderStudio } from "./helpers";

describe("axe: every screen has zero violations", () => {
  for (const topic of TOPICS) {
    it(`${topic} (English, light)`, async () => {
      const h = await renderStudio();
      await act(async () => h.store.navigate(topic));
      expect(await axeViolations()).toEqual([]);
    });
  }
  for (const topic of ["start", "overview", "product", "files", "shortcuts", "prerequisites", "build"] as const) {
    it(`${topic} (Hebrew, dark, right to left)`, async () => {
      const h = await renderStudio({ locale: "he", theme: "dark" });
      await act(async () => h.store.navigate(topic));
      expect(document.documentElement.dir).toBe("rtl");
      expect(await axeViolations()).toEqual([]);
    });
  }
  it("a filtered sub-page with advanced pages shown", async () => {
    const h = await renderStudio();
    await act(async () => { h.store.setAdvanced(true); h.store.navigatePage("firewall"); });
    expect(await axeViolations()).toEqual([]);
    await act(async () => h.store.navigatePage("misc"));
    expect(await axeViolations()).toEqual([]);
  });
  it("product with advanced settings shown", async () => {
    const h = await renderStudio();
    await act(async () => { h.store.navigate("product"); h.store.setAdvanced(true); });
    expect(await axeViolations()).toEqual([]);
  });
  it("shell with problems listed", async () => {
    const h = await renderStudio({ text: "product:\n  name: X\n  version: 1.x\nfiles: []\n" });
    await act(async () => h.store.navigate("product"));
    expect(h.store.getState().problems.length).toBeGreaterThan(0);
    expect(await axeViolations()).toEqual([]);
  });
  it("command palette open", async () => {
    const h = await renderStudio();
    await act(async () => h.store.setPalette(true));
    expect(await axeViolations()).toEqual([]);
  });
  it("YAML and split views", async () => {
    const h = await renderStudio();
    await act(async () => h.store.setViewMode("split"));
    expect(await axeViolations()).toEqual([]);
    await act(async () => h.store.setViewMode("yaml"));
    expect(await axeViolations()).toEqual([]);
  });
  it("high contrast theme", async () => {
    const h = await renderStudio({ theme: "highContrast" });
    await act(async () => h.store.navigate("files"));
    expect(await axeViolations()).toEqual([]);
  });
  it("empty project shows the start screen with the wizard reachable", async () => {
    const h = await renderStudio({ text: "" });
    expect(h.store.getState().screen).toBe("start");
    expect(await axeViolations()).toEqual([]);
  });
});

describe("axe control", () => {
  it("really reports a violation when one exists", async () => {
    const h = await renderStudio();
    const bad = document.createElement("img");
    bad.setAttribute("src", "x.png");
    document.body.appendChild(bad);
    expect((await axeViolations()).some((v) => v.startsWith("image-alt"))).toBe(true);
    bad.remove();
    void h;
  });
});
