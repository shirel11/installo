import { act, fireEvent, screen, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it } from "vitest";
import { PROJECT, renderWithStub } from "./rpcStub";

beforeEach(() => window.localStorage.clear());

const BROKEN = PROJECT("files: [a/\n");
const openEditor = async (text: string) => {
  const h = await renderWithStub(text);
  await act(async () => h.store.setViewMode("yaml"));
  fireEvent.click(await screen.findByRole("button", { name: "Edit the text" }));
  return { ...h, area: screen.getByRole<HTMLTextAreaElement>("textbox", { name: "installo.yaml text" }) };
};

describe("editing the YAML text", () => {
  it("fixes a syntax error inside the app", async () => {
    const h = await openEditor(BROKEN);
    expect(h.store.getState().doc.errors.length).toBeGreaterThan(0);
    fireEvent.change(h.area, { target: { value: h.area.value.replace("[a/", "[a/]") } });
    fireEvent.blur(h.area);
    await waitFor(() => expect(h.text()).toContain("files: [a/]"));
    expect(h.store.getState().doc.errors).toEqual([]);
  });

  it("keeps CRLF line ends, and writes the last keystrokes when the host asks for them", async () => {
    const h = await openEditor(PROJECT("").replace(/\n/g, "\r\n"));
    h.area.focus();
    fireEvent.change(h.area, { target: { value: h.area.value + "files:\n  - a/\n" } });
    await act(async () => h.store.flush());
    expect(h.text().endsWith("files:\r\n  - a/\r\n")).toBe(true);
    expect(h.text()).not.toMatch(/[^\r]\n/);
  });

  it("follows a change made elsewhere", async () => {
    const h = await openEditor(PROJECT(""));
    await act(async () => h.store.edit((d) => d.set(["product", "name"], "Other")));
    await waitFor(() => expect(h.area.value).toContain("name: Other"));
  });
});
