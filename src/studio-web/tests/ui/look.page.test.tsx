import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { autoExpandMore } from "./helpers";
import { PROJECT, renderWithStub } from "./rpcStub";

const docOf = (text: string) => new YamlDoc(text);
const T = 20000;

beforeEach(() => window.localStorage.clear());

type Harness = Awaited<ReturnType<typeof renderWithStub>>;

async function open(h: Harness, advanced = false) {
  await act(async () => {
    h.store.navigatePage("look");
    if (advanced) h.store.setAdvanced(true);
  });
  if (advanced) autoExpandMore();
}

async function fill(label: string | RegExp, value: string, role: "textbox" | "combobox" = "textbox") {
  const box = await screen.findByRole(role, { name: label }, { timeout: T });
  await userEvent.clear(box);
  await userEvent.type(box, value);
  await userEvent.tab();
}

describe("Look and languages page", () => {
  it("is a sub-page of Installer screens", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h);
    expect(await screen.findByRole("heading", { level: 2, name: "Look and languages" })).toBeInTheDocument();
    const nav = screen.getByRole("navigation", { name: "Project sections" });
    expect(within(nav).getByRole("button", { name: "Look and languages" })).toHaveAttribute("aria-current", "page");
    expect(within(nav).getByRole("button", { name: "Screens" })).toBeInTheDocument();
  });

  it("style: Modern is the default and removes the key; each choice says what it means", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\nui:\n  logo: assets/logo.png\n"));
    await open(h);
    const modern = await screen.findByRole("radio", { name: /^Modern \(recommended\)/ });
    expect(modern).toBeChecked();
    expect(screen.getByRole("radio", { name: /^Classic.*one language only/ })).toBeInTheDocument();
    expect(screen.getByRole("radio", { name: /^None.*progress bar/ })).toBeInTheDocument();
    await userEvent.click(screen.getByRole("radio", { name: /^Classic/ }));
    await waitFor(() => expect(docOf(h.text()).get(["ui"])).toEqual({ logo: "assets/logo.png", style: "classic" }));
    await userEvent.click(screen.getByRole("radio", { name: /^None/ }));
    await waitFor(() => expect(docOf(h.text()).get(["ui", "style"])).toBe("none"));
    await userEvent.click(screen.getByRole("radio", { name: /^Modern/ }));
    await waitFor(() => expect(docOf(h.text()).get(["ui"])).toEqual({ logo: "assets/logo.png" }));
  });

  it("logo, accent color with a live swatch, and launch after install", async () => {
    const h = await renderWithStub(PROJECT("files:\n  - source: bin/App.exe\n"));
    await open(h);
    expect(await screen.findByRole("img", { name: "No logo to show" })).toBeInTheDocument();
    await fill(/^Logo/, "assets/logo.png");
    await waitFor(() => expect(docOf(h.text()).get(["ui", "logo"])).toBe("assets/logo.png"));
    expect(screen.getByRole("img", { name: "The Windows accent color" })).toBeInTheDocument();
    await fill(/^Accent color/, "#0F6CBD");
    await waitFor(() => expect(docOf(h.text()).get(["ui", "accent"])).toBe("#0F6CBD"));
    const swatch = await screen.findByRole("img", { name: "Accent color #0F6CBD" });
    expect(swatch.style.backgroundColor).not.toBe("");
    await fill(/^Offer to start the program/, "App.exe", "combobox");
    await waitFor(() => expect(docOf(h.text()).get(["ui", "launchAfterInstall"])).toBe("App.exe"));
    expect(document.querySelector("#look-launch option")).toHaveAttribute("value", "App.exe");
  });

  it("launch after install in the object form: the field shows and edits the path and keeps the other keys", async () => {
    const h = await renderWithStub(PROJECT("files:\n  - source: bin/App.exe\nui:\n  launchAfterInstall:\n    path: bin/App.exe\n    checked: false\n"));
    await open(h);
    const box = await screen.findByRole("combobox", { name: /^Offer to start the program/ }, { timeout: T });
    expect(box).toHaveValue("bin/App.exe");
    await fill(/^Offer to start the program/, "bin/Other.exe", "combobox");
    await waitFor(() => expect(docOf(h.text()).get(["ui", "launchAfterInstall"])).toEqual({ path: "bin/Other.exe", checked: false }));
  });

  it("languages: one list to tick, a default column, and the automatic pick explained in one sentence", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await open(h);
    const list = await screen.findByRole("radiogroup", { name: "Default" });
    expect(within(list).getAllByRole("radio")).toHaveLength(11);
    expect(within(list).getAllByRole("checkbox")).toHaveLength(11);
    expect(screen.getByText(/opens in the user's Windows language when it is in this list, and otherwise in the default language/)).toBeInTheDocument();
    expect(screen.getByText("1 selected")).toBeInTheDocument();
    // The default language is always in the list: its box is locked.
    expect(screen.getByRole("checkbox", { name: /^English/ })).toBeDisabled();
    expect(screen.getByRole("radio", { name: /^Default language: English/ })).toBeChecked();
    await userEvent.click(screen.getByRole("checkbox", { name: /^Hebrew/ }));
    await waitFor(() => expect(docOf(h.text()).get(["ui", "languages"])).toEqual(["en", "he"]));
    await userEvent.click(screen.getByRole("checkbox", { name: /^German/ }));
    await waitFor(() => expect(docOf(h.text()).get(["ui", "languages"])).toEqual(["en", "he", "de"]));
    expect(screen.getByText("3 selected")).toBeInTheDocument();
    // A new default keeps the old one in the list.
    await userEvent.click(screen.getByRole("radio", { name: /^Default language: German/ }));
    await waitFor(() => expect(docOf(h.text()).get(["ui", "languages"])).toEqual(["de", "en", "he"]));
    await userEvent.click(screen.getByRole("checkbox", { name: /^English/ }));
    await userEvent.click(screen.getByRole("checkbox", { name: /^Hebrew/ }));
    await waitFor(() => expect(docOf(h.text()).get(["ui", "languages"])).toEqual(["de"]));
    await userEvent.click(screen.getByRole("radio", { name: /^Default language: English/ }));
    await waitFor(() => expect(docOf(h.text()).get(["ui", "languages"])).toEqual(["en", "de"]));
    await userEvent.click(screen.getByRole("checkbox", { name: /^German/ }));
    await waitFor(() => expect(docOf(h.text()).has(["ui", "languages"])).toBe(false));
  });

  it("reads the default from the list and warns that Classic uses it only", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\nui:\n  style: classic\n  languages: [fr, en]\n"));
    await open(h);
    expect(await screen.findByRole("radio", { name: /^Default language: French/ })).toBeChecked();
    expect(screen.getByRole("checkbox", { name: /^English/ })).toBeChecked();
    expect(screen.getByText(/Classic style uses the default language only/)).toBeInTheDocument();
  });

  it("style: every option has a picture, the chosen one is highlighted, and an explanation says what the style does", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\nui:\n  style: classic\n"));
    await open(h);
    expect(await screen.findByText(/The style decides what the person sees while installing/)).toBeInTheDocument();
    for (const id of ["modern-light", "modern-dark", "classic", "none"]) expect(document.querySelector(`[data-style-sample="${id}"]`)).not.toBeNull();
    expect(document.querySelector('[data-style-card="classic"]')).toHaveAttribute("data-selected", "true");
    expect(document.querySelector('[data-style-card="modern"]')).not.toHaveAttribute("data-selected");
    expect(document.querySelector("[data-accent-sample]")).not.toBeNull();
    await userEvent.click(screen.getByRole("radio", { name: /^Modern/ }));
    await waitFor(() => expect(document.querySelector('[data-style-card="modern"]')).toHaveAttribute("data-selected", "true"));
  });

  it("logo: shows a thumbnail of the chosen file, says when it cannot be shown, and the finish setting links to the Finished screen", async () => {
    const h = await renderWithStub(PROJECT("files:\n  - source: bin/App.exe\nui:\n  logo: assets/logo.png\n"), { "installo/readImage": (p) => (p.path === "assets/logo.png" ? { mimeType: "image/png", data: "AAAA" } : null) });
    await open(h);
    const thumb = await screen.findByRole("img", { name: "Preview of the logo" });
    await waitFor(() => expect(thumb.querySelector("img")?.getAttribute("src")).toBe("data:image/png;base64,AAAA"));
    expect(screen.getByText(/Drawn on the Welcome screen/)).toBeInTheDocument();
    await fill(/^Logo/, "assets/missing.png");
    expect(await screen.findByText(/This file cannot be shown here/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Edit it on the Finished screen" }));
    await waitFor(() => expect(h.store.getState().page).toBe("experience"));
  });

  it("text overrides stay under More options and start from the known texts", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\nui:\n  languages: [en, de]\n"));
    await open(h);
    expect(screen.queryByRole("textbox", { name: /^Find a text/ })).toBeNull();
    await open(h, true);
    const search = await screen.findByRole("textbox", { name: /^Find a text/ }, { timeout: T });
    expect(screen.getByText(/No texts changed yet/)).toBeInTheDocument();
    await userEvent.type(search, "WelcomeTitle");
    const hits = await screen.findByRole("list", { name: "Known texts" });
    await userEvent.click(within(hits).getByRole("button", { name: "Change Eui.WelcomeTitle in en" }));
    await waitFor(() => expect(Object.keys((docOf(h.text()).get(["ui", "strings", "en"]) ?? {}) as object)).toEqual(["Eui.WelcomeTitle"]));
    const row = await screen.findByRole("row", { name: "en Eui.WelcomeTitle" });
    const text = within(row).getByRole("textbox", { name: "New text of Eui.WelcomeTitle" });
    await userEvent.clear(text);
    await userEvent.type(text, "Hi %PRODUCT%");
    await userEvent.tab();
    await waitFor(() => expect(docOf(h.text()).get(["ui", "strings", "en", "Eui.WelcomeTitle"])).toBe("Hi %PRODUCT%"));
    // Another language: the text moves, the key stays.
    await userEvent.selectOptions(within(row).getByRole("combobox", { name: "Language of Eui.WelcomeTitle" }), "de");
    await waitFor(() => expect(docOf(h.text()).get(["ui", "strings"])).toEqual({ de: { "Eui.WelcomeTitle": "Hi %PRODUCT%" } }));
    // A text that loses a placeholder is flagged.
    const moved = await screen.findByRole("row", { name: "de Eui.WelcomeTitle" });
    const box = within(moved).getByRole("textbox", { name: "New text of Eui.WelcomeTitle" });
    await userEvent.clear(box);
    await userEvent.type(box, "Hallo");
    await userEvent.tab();
    expect(await screen.findByText(/other placeholders than the original/)).toBeInTheDocument();
    await userEvent.click(within(moved).getByRole("button", { name: "Remove de Eui.WelcomeTitle" }));
    await waitFor(() => expect(docOf(h.text()).has(["ui", "strings"])).toBe(false));
  });

  it("an unknown text key is flagged and a key cannot be renamed to a taken one", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\nui:\n  strings:\n    en:\n      Next: Go\n      Bogus.Key: x\n"));
    await open(h, true);
    expect(await screen.findByText(/Bogus\.Key is not a known text key/)).toBeInTheDocument();
    const row = await screen.findByRole("row", { name: "en Bogus.Key" });
    const key = within(row).getByRole("combobox", { name: "Text key of Bogus.Key" });
    await userEvent.clear(key);
    await userEvent.type(key, "Next");
    await userEvent.tab();
    expect(Object.keys(docOf(h.text()).get(["ui", "strings", "en"]) as object)).toEqual(["Next", "Bogus.Key"]);
  });
});
