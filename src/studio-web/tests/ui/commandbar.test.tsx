import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { versionBadge } from "../../src/shell/versionLabel";
import { makeT } from "../../src/i18n";
import { axeViolations } from "./helpers";
import { PROJECT, renderWithStub, type RpcHandler } from "./rpcStub";

beforeEach(() => window.localStorage.clear());

const SERVER: Record<string, RpcHandler> = { "installo/version": () => ({ protocolVersion: "1.1" }) };
const ALL = ["new", "open", "save", "saveAs", "close", "undo", "redo", "diff", "preview", "restartServer", "exit", "autoSave", "openRecent", "clearRecent"];

async function desktop(text = PROJECT("files: [a/]\n"), handlers: Record<string, RpcHandler> = {}) {
  const h = await renderWithStub(text, { ...SERVER, ...handlers });
  await waitFor(() => expect(h.store.getState().languageServer).toBe(true));
  const send = (commands: string[]) =>
    act(async () => {
      (h.store as unknown as { onHostMessage: (m: unknown) => void }).onHostMessage({ type: "notification", method: "installo/hostState", params: { commands, autoSave: true, recent: ["C:\\p\\a\\installo.yaml"] } });
    });
  return Object.assign(h, { announce: send });
}

describe("versionBadge", () => {
  const t = makeT("en");
  it("says where from-assembly comes from instead of showing the raw word", () => {
    expect(versionBadge("from-assembly", t)?.label).toBe("Version: from the program");
    expect(versionBadge("from-assembly", t)?.tip).toMatch(/main program file/);
  });
  it("shows a number as it is and nothing when empty", () => {
    expect(versionBadge("1.4.0", t)?.label).toBe("Version: 1.4.0");
    expect(versionBadge("", t)).toBeUndefined();
    expect(versionBadge(undefined, t)).toBeUndefined();
  });
  it("has a Hebrew label", () => {
    expect(versionBadge("from-assembly", makeT("he"))?.label).toBe("גרסה: מהתוכנה");
  });
});

describe("Command bar", () => {
  it("has the file commands only when the host announced them", async () => {
    const h = await desktop();
    expect(screen.queryByRole("button", { name: "New project" })).toBeNull();
    expect(screen.queryByRole("button", { name: "More commands" })).toBeNull();
    await h.announce(ALL);
    for (const name of ["New project", "Open project", "Save", "Build MSI", "Test in Sandbox", "Test UI", "More commands"]) expect(screen.getByRole("button", { name })).toBeInTheDocument();
    expect(screen.getByRole("toolbar", { name: "Project actions" })).toBeInTheDocument();
  });

  it("sends the host command of an icon button", async () => {
    const h = await desktop();
    await h.announce(ALL);
    const spy = vi.spyOn(h.store.client, "hostCommand");
    await userEvent.click(screen.getByRole("button", { name: "Save" }));
    await userEvent.click(screen.getByRole("button", { name: "Open project" }));
    expect(spy.mock.calls.map((c) => c[0])).toEqual(["save", "open"]);
  });

  it("keeps the rare commands in the More menu, each once", async () => {
    const h = await desktop();
    await h.announce(ALL);
    const spy = vi.spyOn(h.store.client, "hostCommand");
    await userEvent.click(screen.getByRole("button", { name: "More commands" }));
    const menu = await screen.findByRole("menu");
    for (const name of ["Save as...", "Open recent", "Close project", "Undo", "Redo", "Diff MSI files...", "Preview installer page...", "Restart the Installo server", "Exit"]) {
      expect(within(menu).getAllByRole("menuitem", { name: new RegExp(`^${name.replace(/[.]/g, "\\.")}`) })).toHaveLength(1);
    }
    expect(within(menu).getByRole("menuitemcheckbox", { name: "Save automatically" })).toBeChecked();
    await userEvent.click(within(menu).getByRole("menuitem", { name: /^Diff MSI files/ }));
    expect(spy).toHaveBeenCalledWith("diff", undefined);
  });

  it("asks before it tests in Windows Sandbox, then runs the test", async () => {
    const h = await desktop(PROJECT("files: [a/]\n"), { "installo/test": () => ({ started: true, success: true, logsFolder: "C:\\logs", steps: [{ name: "install", succeeded: true, log: "install.log" }] }) });
    await userEvent.click(screen.getByRole("button", { name: "Test in Sandbox" }));
    expect(await screen.findByText("Test in Windows Sandbox?")).toBeInTheDocument();
    expect(h.host.calls.some((c) => c.method === "installo/test")).toBe(false);
    await userEvent.click(await screen.findByRole("button", { name: "Start the test", hidden: true }));
    await waitFor(() => expect(h.store.getState().sandbox.status).toBe("done"));
    expect(h.store.getState().page).toBe("results");
  });

  it("shows the version in words and the state on the same bar", async () => {
    await desktop(PROJECT("files: [a/]\n"));
    expect(screen.getByRole("button", { name: /^Version: / })).toBeInTheDocument();
    expect(screen.queryByText("from-assembly")).toBeNull();
  });

  it("has no accessibility violations", async () => {
    const h = await desktop();
    await h.announce(ALL);
    expect(await axeViolations()).toEqual([]);
  });
});

describe("Build and distribute guides", () => {
  it("explains Updates in plain steps and links to the documentation", async () => {
    const h = await desktop(PROJECT("files: [a/]\n"));
    await act(async () => h.store.navigatePage("updates"));
    expect(screen.getByText(/Lets the installed program check for a newer version/)).toBeInTheDocument();
    expect(screen.getByText("You can skip this")).toBeInTheDocument();
    const how = screen.getByRole("heading", { name: "How to use it" });
    expect(within(how.parentElement as HTMLElement).getAllByRole("listitem")).toHaveLength(4);
    expect(screen.getByRole("link", { name: "Learn more" })).toHaveAttribute("href", expect.stringContaining("docs/updates.md"));
  });

  it("explains Profiles and the Profile menu next to Build MSI", async () => {
    const h = await desktop(PROJECT("files: [a/]\n"));
    await act(async () => h.store.navigatePage("variables"));
    expect(screen.getByText(/Choose the profile in the Profile menu next to the Build MSI button/)).toBeInTheDocument();
    expect(screen.getByText("installo build --profile prod")).toBeInTheDocument();
  });

  it("groups the tools and gives the log analyzer its command, a copy button and a last log", async () => {
    const h = await desktop(PROJECT("files: [a/]\n"));
    await act(async () => h.store.navigatePage("tools"));
    expect(screen.getByRole("heading", { name: "When something goes wrong" })).toBeInTheDocument();
    expect(screen.getByText('msiexec /i "Acme.msi" /l*v "install.log"')).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Use the log of the last Sandbox test" })).toHaveAttribute("aria-disabled", "true");
    await act(async () => h.store.setSandbox({ status: "done", result: { logsFolder: "C:\\logs", steps: [{ name: "install", succeeded: false, log: "install.log" }] } }));
    await userEvent.click(screen.getByRole("button", { name: "Use the log of the last Sandbox test" }));
    expect(screen.getByRole("textbox", { name: /Log file/ })).toHaveValue("C:\\logs\\install.log");
  });

  it("has Hebrew guides", async () => {
    const h = await desktop(PROJECT("files: [a/]\n"));
    await act(async () => h.store.setLocale("he"));
    await act(async () => h.store.navigatePage("tools"));
    expect(screen.getByRole("heading", { name: "כשמשהו משתבש" })).toBeInTheDocument();
  });
});
