import { act, configure, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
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

const strip = () => screen.getByRole("toolbar", { name: "Screens of the installer" });
const step = (name: string | RegExp) => within(strip()).getByRole("button", { name });
const names = () => within(strip()).getAllByRole("button").filter((b) => b.hasAttribute("data-step")).map((b) => b.textContent ?? "");
configure({ asyncUtilTimeout: 15000 });
const wait = { timeout: 15000 }; // generous: the suite runs many workers at once

describe("Experience screen: the flow", () => {
  it("lists the screens in the order the user sees them, custom pages between folder and ready", async () => {
    await open();
    expect(screen.getByRole("heading", { name: "Installer screens", level: 2 })).toBeInTheDocument();
    expect(names()).toEqual(["Welcome", "License", "Install folder", "Database connection", "Extras", "Ready to install", "Progress", "Finished", "Modify, repair or remove", "Setup failed", "Setup cancelled"]);
    expect(step("Welcome")).toHaveAttribute("aria-current", "step");
    expect(screen.getByRole("group", { name: "Other situations" })).toBeInTheDocument();
  });

  it("writes the license file of the license screen to product.license", async () => {
    const h = await open({ text: "product:\n  name: X\n  manufacturer: M\n  version: 1.0.0\nfiles: [a/]\n" });
    await userEvent.click(step("License"));
    const box = await screen.findByRole("textbox", { name: "License file (.rtf or .md)" });
    await userEvent.type(box, "LICENSE.md");
    fireEvent.blur(box);
    await waitFor(() => expect(h.text()).toContain("license: LICENSE.md"), wait);
  });

  it("warns above the designer when the installer style is none", async () => {
    await open({ text: YAML.replace("style: modern", "style: none") });
    expect(await screen.findByText(/users see only a progress bar/)).toBeInTheDocument();
  });

  it("has no axe violations", async () => {
    await open();
    expect(await axeViolations(document.querySelector("[data-designer]")!)).toEqual([]);
  });
});

describe("Experience screen: custom pages", () => {
  it("adds a page at the end of pages: and selects it", async () => {
    const h = await open();
    await userEvent.click(within(strip()).getByRole("button", { name: "Screen" }));
    await waitFor(() => expect(h.text()).toContain("id: page3"), wait);
    expect(h.text()).toContain("title: New page");
    await waitFor(() => expect(names()).toContain("New page"));
    expect(names().indexOf("New page")).toBe(5);
    expect(step("New page")).toHaveAttribute("aria-current", "step");
  });

  it("shows the fields of an old style page as blocks of the replica and keeps the page shape when a field is added", async () => {
    const h = await open();
    await userEvent.click(step("Database connection"));
    expect(await screen.findByRole("group", { name: "Field: Server" })).toBeInTheDocument();
    expect(screen.getByRole("group", { name: "Field: Authentication" })).toBeInTheDocument();
    await userEvent.click(within(screen.getByRole("region", { name: "Toolbox" })).getByRole("button", { name: "Input field" }));
    await waitFor(() => expect(h.text()).toContain("label: New field"), wait);
    expect(h.text()).toContain("id: FIELD_1");
  });

  it("edits a field through its properties", async () => {
    const h = await open();
    await userEvent.click(step("Database connection"));
    await userEvent.click(await screen.findByRole("group", { name: "Field: Authentication" }));
    await userEvent.selectOptions(screen.getByRole("combobox", { name: "Type" }), "text");
    await waitFor(() => expect(h.text()).toMatch(/label: Authentication\s+type: text/), wait);
  });
});

describe("Experience screen: real preview", () => {
  it("asks installo/preview for the selected screen with language, theme, size and platform", async () => {
    const h = await open();
    await userEvent.click(screen.getByRole("button", { name: "Real preview" }));
    expect(await screen.findByAltText("Preview of the screen Welcome", {}, wait)).toHaveAttribute("src", expect.stringContaining(PNG));
    expect(h.host.previews.at(-1)).toEqual({ page: "welcome", lang: "en", dark: false, scale: 1, platform: "x64" });
  });

  it("asks the server to draw a custom page by its id", async () => {
    const h = await open();
    await userEvent.click(step("Database connection"));
    await userEvent.click(screen.getByRole("button", { name: "Real preview" }));
    await screen.findByAltText("Preview of the screen Database connection", {}, wait);
    expect(h.host.previews.at(-1)).toEqual({ page: "custom:database", lang: "en", dark: false, scale: 1, platform: "x64" });
  });

  it("does not ask the server for a custom page whose id is not valid yet, and says so", async () => {
    const h = await open({ text: YAML.replace("id: extras", "id: 9 bad") });
    await userEvent.click(step("Extras"));
    await userEvent.click(screen.getByRole("button", { name: "Real preview" }));
    expect(await screen.findByText(/Give the screen a name made of letters/, {}, wait)).toBeInTheDocument();
    expect(h.host.previews.every((p) => !String(p.page).includes("bad"))).toBe(true);
  });

  it("shows the server's reason and the build command when the preview DLL is missing, and nothing is called without a server", async () => {
    await open({
      reply: () => ({ error: { code: -32010, message: "The embedded UI preview DLL (x64) was not found. Build it with: x", data: { reason: "previewDllMissing" } } }),
    });
    await userEvent.click(screen.getByRole("button", { name: "Real preview" }));
    expect(await screen.findByText("The preview is not available here", {}, wait)).toBeInTheDocument();
    expect(screen.getByText("src\\Native\\EmbeddedUi\\build-native.ps1 -Preview")).toBeInTheDocument();
  });

  it("makes no request when there is no server", async () => {
    const h = await open({ server: false });
    await userEvent.click(screen.getByRole("button", { name: "Real preview" }));
    expect(await screen.findByText("The preview is not available here", {}, wait)).toBeInTheDocument();
    expect(h.host.previews).toHaveLength(0);
  });
});
