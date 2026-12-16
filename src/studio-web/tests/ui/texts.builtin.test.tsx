import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import {
  BUILTIN_PREFIX,
  readBuiltIn,
  readCsv,
  resetBuiltInEdits,
  setBuiltInEdits,
  splitBuiltInCells,
  toCsv,
  type BuiltInCatalog,
} from "../../src/screens/texts/textsModel";
import { PROJECT, renderWithStub } from "./rpcStub";

const CATALOG: BuiltInCatalog = {
  groups: [
    {
      id: "welcome",
      texts: [
        { key: "Eui.WelcomeTitle", texts: { en: "Welcome to %PRODUCT% Setup", he: "ברוכים הבאים להתקנת %PRODUCT%" } },
        { key: "Eui.WelcomeHint", texts: { en: "Click %NEXT% to continue.", he: "לחצו %NEXT% להמשך." } },
      ],
    },
    { id: "buttons", texts: [{ key: "Eui.Back", texts: { en: "&Back", he: "&חזרה" } }] },
  ],
};
const langs = ["en", "he"];
const docOf = (t: string) => new YamlDoc(t);
const apply = (d: YamlDoc, edits: ReturnType<typeof setBuiltInEdits>) => {
  let t = d.text;
  for (const e of [...edits].sort((a, b) => b.offset - a.offset)) t = t.slice(0, e.offset) + e.text + t.slice(e.offset + e.length);
  return docOf(t);
};

describe("built-in text model", () => {
  const base = docOf(PROJECT("ui:\n  languages: [en, he]\n  strings:\n    he:\n      Eui.WelcomeTitle: כותרת שלי\n"));
  const groups = readBuiltIn(CATALOG, base.get(["ui", "strings"]), langs);

  it("reads shipped values and the overrides of ui.strings", () => {
    const row = groups[0]!.rows[0]!;
    expect(row.overrides).toEqual({ en: undefined, he: "כותרת שלי" });
    expect(row.defaults["en"]).toBe("Welcome to %PRODUCT% Setup");
    expect(groups[0]!.rows[1]!.overrides).toEqual({ en: undefined, he: undefined });
  });

  it("an edit is stored as ui.strings.<culture>.<Key>; the shipped text or an empty value removes it", () => {
    const hint = groups[0]!.rows[1]!;
    let d = apply(base, setBuiltInEdits(base, hint, "en", "Press %NEXT%."));
    expect(d.get(["ui", "strings", "en", "Eui.WelcomeHint"])).toBe("Press %NEXT%.");
    expect(d.get(["ui", "strings", "he", "Eui.WelcomeTitle"])).toBe("כותרת שלי");
    d = apply(d, setBuiltInEdits(d, hint, "en", "Click %NEXT% to continue."));
    expect(d.has(["ui", "strings", "en"])).toBe(false);
    d = apply(d, resetBuiltInEdits(d, "Eui.WelcomeTitle", "he"));
    expect(d.has(["ui", "strings"])).toBe(false);
  });

  it("exports the built-in texts in use and imports only known keys", () => {
    const csv = toCsv([], langs, groups);
    expect(csv).toContain(`${BUILTIN_PREFIX}Eui.WelcomeTitle`);
    expect(csv).toContain("כותרת שלי");
    const parsed = readCsv(csv, langs);
    const split = splitBuiltInCells([...parsed.cells, { key: "builtin:Nope", culture: "en", value: "x" }, { key: "mine", culture: "en", value: "y" }], groups);
    expect(split.texts).toEqual([{ key: "mine", culture: "en", value: "y" }]);
    expect(split.builtIn.map((c) => c.row.key)).toContain("Eui.WelcomeTitle");
    expect(split.builtIn.some((c) => c.row.key === "Nope")).toBe(false);
  });
});

describe("Translations page: built-in screen texts", () => {
  const P = () => PROJECT("ui:\n  languages: [en, he]\n  strings:\n    he:\n      Eui.WelcomeTitle: כותרת שלי\ntexts:\n  bye:\n    en: Goodbye\n");
  const handlers = { "installo/builtinTexts": () => CATALOG };

  it("lists them in a collapsible group by screen, marks a modified one and resets it", async () => {
    const h = await renderWithStub(P(), handlers);
    await act(async () => h.store.navigatePage("texts"));
    const toggle = await screen.findByRole("button", { name: /Built-in screen texts \(3, 1 modified\)/ });
    expect(toggle).toHaveAttribute("aria-expanded", "false");
    await userEvent.click(toggle);
    await userEvent.click(await screen.findByRole("button", { name: /Welcome \(2, 1 modified\)/ }));
    const he = await screen.findByRole("textbox", { name: /^Eui\.WelcomeTitle: .*עברית/ });
    expect(he).toHaveValue("כותרת שלי");
    expect(screen.getByRole("textbox", { name: /^Eui\.WelcomeTitle: English/ })).toHaveValue("Welcome to %PRODUCT% Setup");
    await userEvent.click(screen.getByRole("button", { name: /^Reset to default: Eui\.WelcomeTitle/ }));
    await waitFor(() => expect(h.text()).not.toContain("Eui.WelcomeTitle"));
    expect(screen.getByRole("textbox", { name: /^Eui\.WelcomeTitle: .*עברית/ })).toHaveValue("ברוכים הבאים להתקנת %PRODUCT%");
  });

  it("a navigation to a built-in text opens its group and focuses that cell", async () => {
    const h = await renderWithStub(P(), handlers);
    await act(async () => h.store.navigatePage("texts", ["ui", "strings", "he", "Eui.WelcomeHint"]));
    const toggle = await screen.findByRole("button", { name: /Built-in screen texts/ });
    expect(toggle).toHaveAttribute("aria-expanded", "true");
    expect(await screen.findByRole("button", { name: /Welcome \(2, 1 modified\)/ })).toHaveAttribute("aria-expanded", "true");
    const cell = await screen.findByRole("textbox", { name: /^Eui\.WelcomeHint: .*עברית/ });
    await waitFor(() => expect(cell).toHaveFocus());
  });

  it("an edit becomes an override in ui.strings and search opens the matches", async () => {
    const h = await renderWithStub(P(), handlers);
    await act(async () => h.store.navigatePage("texts"));
    await userEvent.type(await screen.findByRole("textbox", { name: "Search keys and texts" }), "continue");
    const cell = await screen.findByRole("textbox", { name: /^Eui\.WelcomeHint: English/ });
    expect(screen.queryByRole("textbox", { name: /^Eui\.Back:/ })).toBeNull();
    await userEvent.clear(cell);
    await userEvent.type(cell, "Press Next{Enter}");
    await waitFor(() => expect(docOf(h.text()).get(["ui", "strings", "en", "Eui.WelcomeHint"])).toBe("Press Next"));
    expect(within(screen.getByRole("table", { name: "Built-in screen texts" })).getAllByRole("row").length).toBeGreaterThan(1);
  });
});
