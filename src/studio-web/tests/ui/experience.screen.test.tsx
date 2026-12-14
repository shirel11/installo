import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { App } from "../../src/App";
import { HostClient } from "../../src/host/client";
import { DevHost } from "../../src/host/devHost";
import { METHOD_NOT_FOUND, type WebToHost } from "../../src/host/protocol";
import { StudioStore } from "../../src/state/store";
import { axeViolations } from "./helpers";

// 1x1 transparent PNG.
const PNG = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

const YAML = `product:
  name: Acme Agent
  manufacturer: Acme
  version: 1.0.0
  license: LICENSE.md
platform: x64
scope: perMachine
files:
  - publish/
ui:
  style: modern
pages:
  - id: database
    title: Database connection
    description: Where the data lives.
    when: feature.Server
    fields:
      - id: DB_SERVER
        label: Server
        type: text
        default: localhost
        required: true
      - id: DB_AUTH
        label: Authentication
        type: choice
        options: [Windows, SQL]
  - id: extras
    title: Extras
    fields:
      - id: OPEN_PORT
        label: Open the port
        type: checkbox
`;

type Reply = { result?: unknown; error?: { code: number; message: string; data?: unknown } };

/** A host that plays the language server for `installo/preview` and records what was asked. */
class StubHost extends DevHost {
  readonly previews: Record<string, unknown>[] = [];
  constructor(
    text: string,
    private readonly previewReply: (params: Record<string, unknown>) => Reply,
    private readonly server = true,
  ) {
    super({ text, locale: "en" });
  }
  override send(m: WebToHost): void {
    if (m.type === "rpc") {
      const emit = (this as unknown as { emit(x: unknown): void }).emit.bind(this);
      if (m.method === "installo/version") {
        emit(this.server ? { type: "rpcResult", id: m.id, result: { version: "test" } } : { type: "rpcResult", id: m.id, error: { code: METHOD_NOT_FOUND, message: "no server" } });
        return;
      }
      if (m.method === "installo/preview") {
        const params = m.params as Record<string, unknown>;
        this.previews.push(params);
        emit({ type: "rpcResult", id: m.id, ...this.previewReply(params) });
        return;
      }
    }
    super.send(m);
  }
}

const ok = (): Reply => ({ result: { mimeType: "image/png", png: PNG, width: 640, height: 480, cached: false } });

async function open(opts: { text?: string; reply?: (p: Record<string, unknown>) => Reply; server?: boolean } = {}) {
  let current = opts.text ?? YAML;
  const host = new StubHost(current, opts.reply ?? ok, opts.server ?? true);
  const client = new HostClient(host);
  client.onMessage((m) => {
    if (m.type === "init" || m.type === "textChanged") current = m.text;
  });
  const store = new StudioStore(client);
  render(<App store={store} />);
  await act(async () => store.start());
  await waitFor(() => expect(store.getState().ready).toBe(true));
  await act(async () => store.navigate("experience"));
  return { store, host, text: () => current };
}

const flowOptions = () => within(screen.getByRole("listbox", { name: "Screens in order" })).getAllByRole("option");
const names = () => flowOptions().map((o) => o.querySelector("span:nth-of-type(2) > span")?.textContent ?? "");
const wait = { timeout: 15000 }; // generous: the suite runs many workers at once

describe("Experience screen: the flow", () => {
  it("lists the screens in the order the user sees them, custom pages between folder and ready", async () => {
    await open();
    expect(screen.getByRole("heading", { name: "Installer screens", level: 2 })).toBeInTheDocument();
    expect(names()).toEqual(["Welcome", "License", "Install folder", "Database connection", "Extras", "Ready to install", "Progress", "Finished", "Modify, repair or remove", "Setup failed", "Setup cancelled"]);
    expect(flowOptions()[0]).toHaveAttribute("aria-selected", "true");
    // Maintenance sits in its own group.
    expect(screen.getByRole("group", { name: "Maintenance and other outcomes" })).toBeInTheDocument();
    expect(flowOptions()[3]).toHaveTextContent("Your page, only when feature.Server");
  });

  it("shows the license screen as skipped until a license file is set, then writes it to product.license", async () => {
    const h = await open({ text: "product:\n  name: X\n  manufacturer: M\n  version: 1.0.0\nfiles: [a/]\n" });
    expect(flowOptions()[1]).toHaveTextContent("Skipped: no license file");
    await userEvent.click(flowOptions()[1]!);
    await userEvent.type(screen.getByRole("textbox", { name: "License file (.rtf or .md)" }), "LICENSE.md");
    fireEvent.blur(screen.getByRole("textbox", { name: "License file (.rtf or .md)" }));
    await waitFor(() => expect(h.text()).toContain("license: LICENSE.md"), wait);
    await waitFor(() => expect(flowOptions()[1]).toHaveTextContent("Shown: license file is set"), wait);
  });

  it("changes the installer style in ui.style and warns when it is none", async () => {
    const h = await open();
    await userEvent.selectOptions(screen.getByRole("combobox", { name: "Installer style" }), "none");
    await waitFor(() => expect(h.text()).toContain("style: none"), wait);
    expect(await screen.findByText(/users see only a progress bar/)).toBeInTheDocument();
  });

  it("moves the selection with the arrow keys", async () => {
    await open();
    flowOptions()[0]!.focus();
    await userEvent.keyboard("{ArrowDown}");
    await waitFor(() => expect(flowOptions()[1]).toHaveAttribute("aria-selected", "true"));
    await userEvent.keyboard("{End}");
    await waitFor(() => expect(flowOptions().at(-1)).toHaveAttribute("aria-selected", "true"));
  });

  it("has no axe violations", async () => {
    await open();
    expect(await axeViolations()).toEqual([]);
  });
});

describe("Experience screen: custom pages", () => {
  it("adds a page at the end of pages: and selects it", async () => {
    const h = await open();
    await userEvent.click(screen.getByRole("button", { name: "Add a page" }));
    await waitFor(() => expect(h.text()).toContain("id: page3"), wait);
    expect(h.text()).toContain("title: New page");
    expect(h.text()).toContain("id: FIELD_1");
    await waitFor(() => expect(names()).toContain("New page"));
    expect(names().indexOf("New page")).toBe(5);
    expect(flowOptions()[5]).toHaveAttribute("aria-selected", "true");
  });

  it("reorders custom pages and keeps the moved page selected", async () => {
    const h = await open();
    await userEvent.click(flowOptions()[3]!);
    await userEvent.click(screen.getByRole("button", { name: "Move page down" }));
    await waitFor(() => expect(h.text().indexOf("id: extras")).toBeLessThan(h.text().indexOf("id: database")), wait);
    await waitFor(() => expect(names().slice(3, 5)).toEqual(["Extras", "Database connection"]));
    expect(flowOptions()[4]).toHaveAttribute("aria-selected", "true");
  });

  it("renames a page through its title field and deletes a page", async () => {
    const h = await open();
    await userEvent.click(flowOptions()[4]!);
    const title = screen.getByRole("textbox", { name: "Page title" });
    await userEvent.clear(title);
    await userEvent.type(title, "More options");
    fireEvent.blur(title);
    await waitFor(() => expect(h.text()).toContain("title: More options"), wait);
    await userEvent.click(screen.getByRole("button", { name: "Delete page" }));
    await waitFor(() => expect(h.text()).not.toContain("id: extras"), wait);
    expect(h.text()).toContain("id: database");
  });

  it("edits fields: type, required, choices, and adds a field", async () => {
    const h = await open();
    await userEvent.click(flowOptions()[3]!);
    const card = screen.getByRole("group", { name: "Field 2" });
    await userEvent.selectOptions(within(card).getByRole("combobox", { name: "Type" }), "text");
    await waitFor(() => expect(h.text()).toMatch(/label: Authentication\s+type: text/), wait);
    await userEvent.click(within(screen.getByRole("group", { name: "Field 1" })).getByRole("checkbox", { name: "Required" }));
    await waitFor(() => expect(h.text()).not.toMatch(/required: true/), wait);
    await userEvent.click(screen.getByRole("button", { name: "Add a field" }));
    await waitFor(() => expect(h.text()).toContain("id: FIELD_1"), wait);
    expect(h.text()).toContain("label: New field");
  });

  it("writes choices as a YAML list", async () => {
    const h = await open({ text: YAML.replace("options: [Windows, SQL]", "options: [Windows, SQL]") });
    await userEvent.click(flowOptions()[3]!);
    const box = within(screen.getByRole("group", { name: "Field 2" })).getByRole("textbox", { name: "Choices (comma separated)" });
    await userEvent.clear(box);
    await userEvent.type(box, "Windows, SQL, Token");
    fireEvent.blur(box);
    await waitFor(() => expect(h.text()).toMatch(/options: \[Windows, SQL, Token\]/), wait);
  });

  it("asks the server to draw the custom page and shows its image, not the sketch", async () => {
    const h = await open();
    await userEvent.click(flowOptions()[3]!);
    expect(await screen.findByRole("img", { name: "Preview of the screen Database connection" }, wait)).toHaveAttribute("src", expect.stringContaining(PNG));
    await waitFor(() => expect(h.host.previews.at(-1)).toEqual({ page: "custom:database", lang: "en", dark: false, scale: 1, platform: "x64" }), wait);
    expect(screen.queryByRole("group", { name: "Sketch of the page Database connection" })).toBeNull();
    expect(screen.queryByText(/sample product text/)).toBeNull();
  });

  it("falls back to the schematic of the page when the preview is not available", async () => {
    await open({ reply: (p) => (String(p.page).startsWith("custom") ? { error: { code: -32010, message: "Rendering took too long.", data: { reason: "previewTimeout" } } } : ok()) });
    await userEvent.click(flowOptions()[3]!);
    const sketch = await screen.findByRole("group", { name: "Sketch of the page Database connection" }, wait);
    expect(within(sketch).getByText("Server *")).toBeInTheDocument();
    expect(within(sketch).getByText("Authentication")).toBeInTheDocument();
    expect(within(sketch).getByText("Windows")).toBeInTheDocument(); // radio choice
    expect(screen.getByText(/shown because the live preview is not available/)).toBeInTheDocument();
  });

  it("does not ask the server for a custom page whose id is not valid yet", async () => {
    const h = await open({ text: YAML.replace("id: extras", "id: 9 bad") });
    await userEvent.click(flowOptions()[4]!);
    expect(screen.getByRole("group", { name: "Sketch of the page Extras" })).toBeInTheDocument();
    await new Promise((r) => setTimeout(r, 500));
    expect(h.host.previews.every((p) => !String(p.page).includes("bad"))).toBe(true);
  });
});

describe("Experience screen: live preview", () => {
  it("asks installo/preview for the selected screen with language, theme, size and platform", async () => {
    const h = await open();
    expect(await screen.findByRole("img", { name: "Preview of the screen Welcome" }, wait)).toHaveAttribute("src", expect.stringContaining(PNG));
    expect(h.host.previews.at(-1)).toEqual({ page: "welcome", lang: "en", dark: false, scale: 1, platform: "x64" });

    await userEvent.click(flowOptions().find((o) => /Ready to install/.test(o.textContent!))!);
    await waitFor(() => expect(h.host.previews.at(-1)).toEqual({ page: "ready", lang: "en", dark: false, scale: 1, platform: "x64", shield: true }), wait);

    await userEvent.click(flowOptions().find((o) => /Progress/.test(o.textContent!))!);
    await waitFor(() => expect(h.host.previews.at(-1)).toMatchObject({ page: "progress", percent: 42 }), wait);

    await userEvent.click(flowOptions().find((o) => /Finished/.test(o.textContent!))!);
    await waitFor(() => expect(h.host.previews.at(-1)).toMatchObject({ page: "ok" }), wait);

    await userEvent.selectOptions(screen.getByRole("combobox", { name: "Language" }), "he");
    await userEvent.click(screen.getByRole("switch", { name: "Dark" }));
    await userEvent.selectOptions(screen.getByRole("combobox", { name: "Size" }), "1.5");
    await waitFor(() => expect(h.host.previews.at(-1)).toEqual({ page: "ok", lang: "he", dark: true, scale: 1.5, platform: "x64" }), wait);
  });

  it("says so only when the server drew sample text, and why", async () => {
    await open({ reply: () => ({ result: { mimeType: "image/png", png: PNG, width: 640, height: 480, cached: false, usedSample: true, reason: "The document could not be parsed: line 3" } }) });
    expect(await screen.findByText(/preview uses sample product text/, {}, wait)).toBeInTheDocument();
    expect(screen.getByText("The document could not be parsed: line 3")).toBeInTheDocument();
  });

  it("shows no sample note when the project was drawn", async () => {
    await open({ reply: () => ({ result: { mimeType: "image/png", png: PNG, width: 640, height: 480, cached: false, usedSample: false } }) });
    await screen.findByRole("img", { name: "Preview of the screen Welcome" }, wait);
    expect(screen.queryByText(/sample product text/)).toBeNull();
  });

  it("uses the project's platform and no shield for a per-user install", async () => {
    const h = await open({ text: YAML.replace("platform: x64", "platform: arm64").replace("scope: perMachine", "scope: perUser") });
    await userEvent.click(flowOptions().find((o) => /Ready to install/.test(o.textContent!))!);
    await waitFor(() => expect(h.host.previews.at(-1)).toEqual({ page: "ready", lang: "en", dark: false, scale: 1, platform: "arm64", shield: false }), wait);
  });

  it("shows the server's reason and the build command when the preview DLL is missing", async () => {
    await open({
      reply: () => ({ error: { code: -32010, message: "The embedded UI preview DLL (x64) was not found. Build it with: x", data: { reason: "previewDllMissing" } } }),
    });
    expect(await screen.findByText("The preview is not available here", {}, wait)).toBeInTheDocument();
    expect(screen.getByText(/Reason: The embedded UI preview DLL \(x64\) was not found/)).toBeInTheDocument();
    expect(screen.getByText("src\\Native\\EmbeddedUi\\build-native.ps1 -Preview")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Try again" })).toBeInTheDocument();
  });

  it("explains that there is no server in a plain browser and does not call it", async () => {
    const h = await open({ server: false });
    expect(await screen.findByText(/does not run in a plain browser/, {}, wait)).toBeInTheDocument();
    expect(h.host.previews).toHaveLength(0);
  });

  it("shows a plain error for other failures and ignores a superseded request", async () => {
    await open({ reply: (p) => (p.page === "welcome" ? { error: { code: -32800, message: "cancelled" } } : { error: { code: -32010, message: "Rendering took too long.", data: { reason: "previewTimeout" } } }) });
    await userEvent.click(flowOptions()[1]!);
    expect(await screen.findByText("The preview could not be drawn", {}, wait)).toBeInTheDocument();
    expect(screen.getByText("Rendering took too long.")).toBeInTheDocument();
  });
});
