import { FluentProvider, webLightTheme } from "@fluentui/react-components";
import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { describe, expect, it } from "vitest";
import { ValueInput } from "../../src/components";
import { HostClient } from "../../src/host/client";
import { StudioProvider } from "../../src/state/context";
import { StudioStore } from "../../src/state/store";
import { checkTokens, filterGroups, insertAt, localCatalog, makeTextKey } from "../../src/state/references";
import { StubHost, PROJECT } from "./rpcStub";
import { YamlDoc } from "../../src/doc/yamlDoc";
import type { RefType } from "../../src/state/references";

const YAML = PROJECT(`variables:
  Company: Acme
  logoName: app
assets:
  logo: res/logo.png
  setup: res/setup.ico
  guide: docs/guide.pdf
texts:
  welcome:
    en: Welcome
    he: ברוכים הבאים
services:
  - name: AcmeAgent
features:
  - id: Core
    title: Core
`);

function Harness({ type, initial = "" }: { type: RefType; initial?: string }) {
  const [v, setV] = useState(initial);
  return (
    <>
      <ValueInput value={v} onChange={setV} type={type} label="Value" />
      <output data-testid="out">{v}</output>
    </>
  );
}

async function setup(type: RefType, initial = "", handlers = {}) {
  const host = new StubHost(YAML, handlers);
  const client = new HostClient(host);
  const store = new StudioStore(client);
  render(
    <FluentProvider theme={webLightTheme}>
      <StudioProvider store={store}>
        <Harness type={type} initial={initial} />
      </StudioProvider>
    </FluentProvider>,
  );
  await act(async () => store.start());
  await waitFor(() => expect(store.getState().ready).toBe(true));
  return { store, host };
}

describe("references helpers", () => {
  const cat = localCatalog(new YamlDoc(YAML).toJS() as Record<string, unknown>);
  it("filters by field type", () => {
    const ids = (t: RefType) => filterGroups(cat.groups, t, "").map((g) => g.id);
    expect(ids("icon")).toEqual(expect.arrayContaining(["variables", "assets"]));
    expect(filterGroups(cat.groups, "icon", "").find((g) => g.id === "assets")!.items.map((i) => i.name)).toEqual(["logo", "setup"]);
    expect(ids("feature")).toEqual(["features"]);
    expect(ids("service")).toEqual(["services"]);
    expect(ids("account")).toContain("accounts");
    expect(ids("text")).toContain("texts");
    expect(ids("path")).not.toContain("texts");
  });
  it("searches names, inserts and values", () => {
    expect(filterGroups(cat.groups, "any", "acme").flatMap((g) => g.items.map((i) => i.name))).toEqual(expect.arrayContaining(["Company", "AcmeAgent"]));
  });
  it("inserts at the caret", () => {
    expect(insertAt("C:\\x\\y", 4, 4, "${a}")).toEqual({ value: "C:\\x${a}\\y", caret: 8 });
    expect(insertAt("abc", 1, 2, "Z").value).toBe("aZc");
  });
  it("checks tokens and suggests", () => {
    const c = checkTokens("${Compny}-${Company}-${env:PATH}-${zzzzzzzzzzzz}", cat);
    expect(c.map((x) => x.known)).toEqual([false, true, true, false]);
    expect(c[0]!.suggestion).toBe("${Company}");
    expect(c[3]!.suggestion).toBeUndefined();
  });
  it("makes unique text keys", () => {
    expect(makeTextKey("Welcome to Acme!", [])).toBe("welcome.to.acme");
    expect(makeTextKey("Welcome", ["welcome"])).toBe("welcome.2");
    expect(makeTextKey("!!!", [])).toBe("text");
  });
});

describe("ValueInput", () => {
  it("opens the list from the button, filters by type, and inserts at the caret", async () => {
    await setup("icon", "ab");
    const input = screen.getByRole("textbox", { name: "Value" });
    await userEvent.click(input);
    await userEvent.keyboard("{Home}{ArrowRight}");
    await userEvent.click(screen.getByRole("button", { name: "Insert a reference" }));
    const list = await screen.findByRole("listbox", { name: "References you can insert" });
    await waitFor(() => expect(within(list).getAllByRole("option").length).toBeGreaterThan(0));
    expect(within(list).queryByText("${asset:guide}")).toBeNull();
    await userEvent.click(within(list).getByText("${asset:logo}"));
    expect(screen.getByTestId("out")).toHaveTextContent("a${asset:logo}b");
  });

  it("returns the focus to the field after choosing, with the caret after the inserted text", async () => {
    await setup("text", "x");
    const input = screen.getByRole("textbox", { name: "Value" }) as HTMLInputElement;
    await userEvent.click(input);
    await userEvent.keyboard("{Control>} {/Control}");
    await userEvent.type(await screen.findByRole("textbox", { name: "Search references" }), "welc");
    await waitFor(() => expect(screen.getAllByRole("option")).toHaveLength(1));
    await userEvent.keyboard("{Enter}");
    await waitFor(() => expect(document.activeElement).toBe(input));
    expect(input.selectionStart).toBe(input.value.length);
    expect(input.value).toBe("x${text:welcome}");
  });

  it("choosing from the button when the field was never focused appends at the end and focuses the field", async () => {
    await setup("icon", "ab");
    const input = screen.getByRole("textbox", { name: "Value" }) as HTMLInputElement;
    await userEvent.click(screen.getByRole("button", { name: "Insert a reference" }));
    const list = await screen.findByRole("listbox", { name: "References you can insert" });
    await waitFor(() => expect(within(list).getAllByRole("option").length).toBeGreaterThan(0));
    await userEvent.click(within(list).getByText("${asset:logo}"));
    expect(screen.getByTestId("out")).toHaveTextContent("ab${asset:logo}");
    await waitFor(() => expect(document.activeElement).toBe(input));
  });

  it("opens with Ctrl+Space, filters while typing and chooses with the keyboard", async () => {
    await setup("text");
    await userEvent.click(screen.getByRole("textbox", { name: "Value" }));
    await userEvent.keyboard("{Control>} {/Control}");
    const search = await screen.findByRole("textbox", { name: "Search references" });
    await userEvent.type(search, "welc");
    await waitFor(() => expect(screen.getAllByRole("option")).toHaveLength(1));
    await userEvent.keyboard("{Enter}");
    expect(screen.getByTestId("out")).toHaveTextContent("${text:welcome}");
  });

  it("moves the active option with the arrow keys", async () => {
    await setup("feature");
    await userEvent.click(screen.getByRole("button", { name: "Insert a reference" }));
    await screen.findByRole("option", { name: /Core/ });
    await userEvent.keyboard("{ArrowDown}{ArrowUp}{Enter}");
    expect(screen.getByTestId("out")).toHaveTextContent("Core");
  });

  it("never blocks free typing and warns about an unknown reference with a suggestion", async () => {
    await setup("text", "x");
    const input = screen.getByRole("textbox", { name: "Value" });
    await userEvent.clear(input);
    await userEvent.type(input, "Hello ${{Compny}");
    expect(await screen.findByText(/Did you mean \$\{Company\}/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Use ${Company}" }));
    expect(screen.getByTestId("out")).toHaveTextContent("Hello ${Company}");
    await waitFor(() => expect(screen.queryByText(/Unknown reference/)).toBeNull());
  });

  it("uses the server list when the server answers installo/references", async () => {
    const { host } = await setup("any", "", { "installo/references": () => ({ groups: [{ id: "variables", title: "Variables", items: [{ name: "FromServer", insert: "${FromServer}", kind: "variable", type: "text", description: "d", value: "1" }] }] }) });
    await userEvent.click(screen.getByRole("button", { name: "Insert a reference" }));
    expect(await screen.findByText("${FromServer}")).toBeInTheDocument();
    expect(host.calls.some((c) => c.method === "installo/references")).toBe(true);
  });

  it("makes the typed text translatable through the floating panel", async () => {
    const { store } = await setup("text", "Hello world");
    await userEvent.click(screen.getByRole("button", { name: "Insert a reference" }));
    await userEvent.click(await screen.findByRole("button", { name: "Make this text translatable..." }));
    expect(await screen.findByDisplayValue("hello_world")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Save and insert" }));
    expect(screen.getByTestId("out")).toHaveTextContent("${text:hello_world}");
    await waitFor(() => expect(store.getState().doc.get(["texts", "hello_world"])).toBe("Hello world"));
  });
});
