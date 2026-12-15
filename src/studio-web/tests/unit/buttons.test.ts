import { describe, expect, it } from "vitest";
import { validateProject } from "../../src/schema/validate";
import { applyEdits, YamlDoc } from "../../src/doc/yamlDoc";
import { addButton, moveButton, removeButton, resetButtons, setButtonHidden, setButtonText } from "../../src/screens/experience/buttonEdits";
import { canDeleteButton, defaultStandard, nextButtonId, readButtons, validButtonId, whyNotHide } from "../../src/screens/experience/buttons";
import { SCREEN_CARD, readScreenModel } from "../../src/screens/experience/blocks";
import { checkPropertyName, suggestPropertyName, PROPERTY_PATTERN } from "../../src/designer/propertyName";
import { resolveTextKeys, textIn, translationPath, wholeKey } from "../../src/designer/textKeys";
import { sampleVersion } from "../../src/designer/Canvas";

const BASE = `product:
  name: A
  manufacturer: M
  version: from-assembly
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
files: [a/]
`;

const apply = (text: string, build: (d: YamlDoc) => ReturnType<ReturnType<typeof setButtonText>>) => applyEdits(text, build(new YamlDoc(text)));
const model = (text: string, screen: Parameters<typeof readScreenModel>[1] = "ready") => readScreenModel(new YamlDoc(text).get([]) as Record<string, unknown>, screen);

describe("default footer of each screen", () => {
  it("lists the standard buttons the flow gives it", () => {
    expect(defaultStandard({ screen: "welcome" })).toEqual(["next", "cancel"]);
    expect(defaultStandard({ screen: "license" })).toEqual(["back", "next", "cancel"]);
    expect(defaultStandard({ screen: "progress" })).toEqual(["cancel"]);
    expect(defaultStandard({ screen: "progress", cancelVisible: false })).toEqual([]);
    expect(defaultStandard({ screen: "finish" })).toEqual(["next"]);
    expect(defaultStandard({ screen: "maint" })).toEqual(["cancel"]);
  });

  it("reads the default set as virtual items and a written list as real ones", () => {
    const m = model(BASE);
    expect(m.buttons.map((b) => [b.key, b.std, b.virtual])).toEqual([
      ["ui.screens.ready.buttons.0", "back", true],
      ["ui.screens.ready.buttons.1", "next", true],
      ["ui.screens.ready.buttons.2", "cancel", true],
    ]);
    const written = model(`${BASE}ui:\n  screens:\n    ready:\n      buttons:\n        - { id: help, text: Help, action: { open: "https://x.y" }, side: start, style: link }\n        - { button: next, text: Go }\n        - { button: cancel, hidden: true }\n`);
    expect(written.buttons.map((b) => [b.id, b.std ?? b.actionKind, b.text, b.hidden, b.side, b.style, b.virtual])).toEqual([
      ["help", "open", "Help", false, "start", "link", false],
      ["next", "next", "Go", false, "end", "default", false],
      ["cancel", "cancel", "", true, "end", "default", false],
    ]);
  });

  it("knows which items may be hidden or deleted", () => {
    const m = model(BASE);
    expect(whyNotHide(m.buttons[1]!)).toBe("nextHidden");
    expect(whyNotHide(m.buttons[2]!)).toBeUndefined();
    expect(canDeleteButton(m.buttons[2]!)).toBe(false);
  });

  it("gives screens their default card", () => {
    expect(SCREEN_CARD.license).toBe(true);
    expect(model(BASE).card).toBe(false);
    expect(model(`${BASE}ui:\n  screens:\n    ready:\n      card: true\n`).card).toBe(true);
    expect(model(BASE).descriptionSet).toBe(false);
    expect(model(`${BASE}ui:\n  screens:\n    ready:\n      description: ""\n`).descriptionSet).toBe(true);
  });

  it("makes ids and valid names", () => {
    expect(nextButtonId([])).toBe("help");
    expect(nextButtonId(readButtons([{ id: "help" }], ["b"], { screen: "ready" }))).toBe("help2");
    expect(validButtonId("help-me")).toBe(true);
    expect(validButtonId("Help me")).toBe(false);
  });
});

describe("footer edits", () => {
  it("the first edit writes the default list, then changes it, in one step", () => {
    const m = model(BASE);
    const out = apply(BASE, setButtonText(m, m.buttons[1]!, "Go"));
    expect(out).toContain("- button: back");
    expect(out).toContain("text: Go");
    expect(model(out).buttons.map((b) => [b.std, b.text, b.virtual])).toEqual([["back", "", false], ["next", "Go", false], ["cancel", "", false]]);
  });

  it("moves, hides, shows, adds and removes", () => {
    let text = BASE;
    let m = model(text);
    text = apply(text, moveButton(m, 2, 0));
    m = model(text);
    expect(m.buttons.map((b) => b.std)).toEqual(["cancel", "back", "next"]);
    text = apply(text, setButtonHidden(m, m.buttons[0]!, true));
    m = model(text);
    expect(m.buttons[0]!.hidden).toBe(true);
    text = apply(text, setButtonHidden(m, m.buttons[0]!, false));
    m = model(text);
    expect(m.buttons[0]!.hidden).toBe(false);
    expect(text).not.toContain("hidden");
    text = apply(text, addButton(m, { id: "help", text: "Help", action: { open: "https://example.com" } }, 1));
    m = model(text);
    expect(m.buttons.map((b) => b.id)).toEqual(["cancel", "help", "back", "next"]);
    text = apply(text, removeButton(m, m.buttons[1]!));
    expect(model(text).buttons.map((b) => b.id)).toEqual(["cancel", "back", "next"]);
    text = apply(text, resetButtons(model(text)));
    expect(model(text).buttons.every((b) => b.virtual)).toBe(true);
  });

  it("adds a button to a screen whose default footer is empty", () => {
    const m = model(BASE, "progress");
    const none = readScreenModel(new YamlDoc(BASE).get([]) as Record<string, unknown>, "progress");
    expect(m.buttons.map((b) => b.std)).toEqual(["cancel"]);
    const out = apply(BASE, addButton(none, { id: "help", text: "Help", action: { open: "https://example.com" } }));
    expect(model(out, "progress").buttons.map((b) => b.id)).toEqual(["cancel", "help"]);
  });
});

describe("property names", () => {
  const none = new Set<string>();
  it("uses the pattern of Installo.Core", () => {
    expect(PROPERTY_PATTERN).toBe("^(?!INSTALLO_)[A-Z_][A-Z0-9_]{0,39}$");
  });

  it("accepts valid names and the lower case form of one (saved in upper case)", () => {
    expect(checkPropertyName("DB_SERVER", none).issue).toBeUndefined();
    expect(checkPropertyName("_X1", none).issue).toBeUndefined();
    const lower = checkPropertyName("db_server", none);
    expect(lower.issue).toBeUndefined();
    expect(lower.willUppercase).toBe(true);
    expect(lower.saved).toBe("DB_SERVER");
  });

  it("says what is wrong", () => {
    expect(checkPropertyName("", none).issue).toBe("empty");
    expect(checkPropertyName("1ABC", none).issue).toBe("start");
    expect(checkPropertyName("A-B", none).issue).toBe("chars");
    expect(checkPropertyName("A.B", none).issue).toBe("chars");
    expect(checkPropertyName("A".repeat(41), none).issue).toBe("long");
    expect(checkPropertyName("INSTALLDIR", none).issue).toBe("reserved");
    expect(checkPropertyName("INSTALLO_X", none).issue).toBe("reserved");
    expect(checkPropertyName("DB_SERVER", new Set(["DB_SERVER"])).issue).toBe("duplicate");
  });

  it("follows a rule that the server sends", () => {
    expect(checkPropertyName("ABCD", none, { pattern: "^[A-Z]{1,3}$" }).issue).toBe("format");
    expect(checkPropertyName("ABC", none, { pattern: "^[A-Z]{1,3}$" }).issue).toBeUndefined();
    expect(checkPropertyName("ABC", none, { reserved: ["ABC"] }).issue).toBe("reserved");
  });

  it("suggests a name from a label", () => {
    expect(suggestPropertyName("Server name")).toBe("SERVER_NAME");
    expect(suggestPropertyName("  Port (1433) ")).toBe("PORT_1433");
    expect(suggestPropertyName("3rd party")).toBe("_3RD_PARTY");
    expect(suggestPropertyName("שרת")).toBe("");
    expect(PROPERTY_PATTERN && new RegExp(PROPERTY_PATTERN).test(suggestPropertyName("Server name"))).toBe(true);
  });
});

describe("text keys on the canvas", () => {
  const texts = { welcome: { en: "Hello", "he-IL": "שלום" }, same: "Same", only: { en: "Only" } };
  it("finds a reference and its translation in the canvas language", () => {
    expect(wholeKey("${text:welcome}")).toBe("welcome");
    expect(wholeKey("x ${text:welcome}")).toBeUndefined();
    expect(textIn(texts.welcome, "he")).toBe("שלום");
    expect(textIn(texts.welcome, "en")).toBe("Hello");
    expect(textIn(texts.same, "he")).toBe("Same");
    expect(textIn(texts.only, "he")).toBe("Only");
  });

  it("resolves the references of a text and leaves unknown ones", () => {
    const r = resolveTextKeys(texts, "he");
    expect(r("${text:welcome}!")).toBe("שלום!");
    expect(r("${text:nope}")).toBe("${text:nope}");
    expect(r("plain")).toBe("plain");
  });

  it("writes an edit to the translation of the language, or the plain string", () => {
    expect(translationPath(texts, "welcome", "he")).toEqual(["texts", "welcome", "he-IL"]);
    expect(translationPath(texts, "welcome", "en")).toEqual(["texts", "welcome", "en"]);
    expect(translationPath(texts, "only", "he")).toEqual(["texts", "only", "he"]);
    expect(translationPath(texts, "same", "he")).toEqual(["texts", "same"]);
  });
});

describe("version on the canvas", () => {
  it("shows a number as it is and a neutral sample for from-assembly", () => {
    expect(sampleVersion("2.4.1")).toBe("2.4.1");
    expect(sampleVersion("from-assembly")).toBe("1.0.0");
    expect(sampleVersion("")).toBe("1.0.0");
  });
});

describe("what the designer writes is accepted by the schema", () => {
  const issues = (text: string) => validateProject(new YamlDoc(text).toJS());

  it("accepts the default list, a custom button of every action, card and buttons on a custom page", () => {
    const m = model(BASE);
    let text = apply(BASE, setButtonText(m, m.buttons[1]!, "Start now"));
    expect(issues(text)).toEqual([]);
    for (const [i, action] of [{ open: "https://example.com" }, { run: "tool.exe", args: "/x", wait: true }, { goto: "features" }, { copy: "[ProductName]" }].entries()) {
      const cur = model(text);
      text = apply(text, addButton(cur, { id: `b${i}`, text: "Help", action, side: "start", style: "link" }));
      expect(issues(text)).toEqual([]);
    }
    const page = `${BASE}pages:\n  - id: p\n    title: P\n    card: false\n    buttons:\n      - { button: next, text: Go }\n      - { id: help, text: Help, action: { open: "https://x.y" } }\n    blocks:\n      - text: Hi\n`;
    expect(issues(page)).toEqual([]);
    expect(issues(`${BASE}ui:\n  screens:\n    finish:\n      card: true\n      buttons:\n        - { button: next, text: Close }\n`)).toEqual([]);
  });
});
