import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { PROJECT, renderWithStub } from "./rpcStub";

const docOf = (text: string) => new YamlDoc(text);
const open = async (extra: string) => {
  const h = await renderWithStub(PROJECT(extra));
  await act(async () => h.store.navigatePage("parts"));
  return h;
};

describe("Optional parts page", () => {
  it("has its own page under What gets installed and explains the selection screen", async () => {
    const h = await open("files: [a/]\n");
    expect(screen.getByRole("heading", { level: 2, name: "Optional parts" })).toBeInTheDocument();
    expect(screen.getByText(/Everything is installed together/)).toBeInTheDocument();
    expect(screen.getByText(/shows a selection screen automatically/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Open installer screens" }));
    expect(h.store.getState().screen).toBe("experience");
  });

  it("adding the first part creates the main part too", async () => {
    const h = await open("files: [a/]\n");
    await userEvent.click(screen.getByRole("button", { name: "Add an optional part" }));
    await waitFor(() => expect(docOf(h.text()).get(["features"])).toEqual([{ id: "Main", title: "Main program", required: true }, { id: "Newpart", title: "New part", default: false }]));
  });

  it("renames, describes and sets defaults; nests with indent and outdent", async () => {
    const h = await open("files: [a/]\nfeatures:\n  - id: Main\n  - id: Docs\n    title: Documentation\n  - id: Samples\n");
    const card = screen.getByRole("group", { name: "Samples" });
    await userEvent.click(within(card).getAllByRole("button", { expanded: false })[0]!);
    const name = await within(card).findByRole("textbox", { name: /Name shown to the user/ });
    await userEvent.clear(name);
    await userEvent.type(name, "Code samples");
    await waitFor(() => expect(docOf(h.text()).get(["features", 2, "title"])).toBe("Code samples"));
    await userEvent.click(screen.getByRole("button", { name: "Make Code samples part of the part above" }));
    await waitFor(() => expect(docOf(h.text()).get(["features", 1, "features", 0, "id"])).toBe("Samples"));
    await userEvent.click(screen.getByRole("button", { name: "Move Code samples out to the level above" }));
    await waitFor(() => expect(docOf(h.text()).get(["features", 2, "id"])).toBe("Samples"));
    expect(docOf(h.text()).has(["features", 1, "features"])).toBe(false);
  });

  it("tells how many file rules use each part", async () => {
    await open("files:\n  - source: a/\n  - source: d/\n    feature: Docs\n  - source: e/\n    feature: Docs\nfeatures:\n  - id: Main\n  - id: Docs\n    title: Documentation\n");
    expect(screen.getByText(/Used by 2 file rules/)).toBeInTheDocument();
  });

  it("deleting a part that is in use offers to move its content to the main part", async () => {
    const h = await open("files:\n  - source: a/\n  - source: d/\n    feature: Docs\nfeatures:\n  - id: Main\n  - id: Docs\n    title: Documentation\n");
    await userEvent.click(screen.getByRole("button", { name: "Delete Documentation" }));
    // Under load Fluent can leave the modal tree marked aria-hidden for a while, so look inside the open dialog with hidden: true.
    const dialog = await screen.findByRole("dialog", { hidden: true });
    expect(within(dialog).getByText(/1 file rule still belongs to this part/)).toBeInTheDocument();
    await userEvent.click(within(dialog).getByRole("button", { name: /Move to Main and delete/, hidden: true }));
    await waitFor(() => expect(docOf(h.text()).get(["features"])).toEqual([{ id: "Main" }]));
    expect(docOf(h.text()).get(["files"])).toEqual([{ source: "a/" }, { source: "d/" }]);
  });

  it("deleting an unused part needs no question", async () => {
    const h = await open("files: [a/]\nfeatures:\n  - id: Main\n  - id: Extra\n");
    await userEvent.click(screen.getByRole("button", { name: "Delete Extra" }));
    await waitFor(() => expect(docOf(h.text()).get(["features"])).toEqual([{ id: "Main" }]));
    expect(screen.queryByRole("dialog")).toBeNull();
  });
});
