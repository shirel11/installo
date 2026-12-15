// Regression tests of the end-to-end bugs D1 to D15 that need no browser: seeds, bar placement, the drop fallback, the footer sides, the replica, the wording.
import { describe, expect, it } from "vitest";
import { applyEdits, YamlDoc } from "../../src/doc/yamlDoc";
import { placeBar } from "../../src/designer/barPlacement";
import { findDrop, type Geometry, type Rect } from "../../src/designer/geometry";
import { footerDropAt } from "../../src/designer/footerDrag";
import { projectLanguages, seedTexts } from "../../src/designer/seed";
import { addTextEntryEdits, baseCulture, keyRef } from "../../src/designer/textKeys";
import { listenForPreview, previewPending, requestPreview } from "../../src/designer/previewBus";
import { builtInTexts } from "../../src/designer/replica";
import { moveButtonToSide, setButtonSide } from "../../src/screens/experience/buttonEdits";
import { newBlockValue, paletteFor, readPageModel, readScreenModel, type ScreenModel } from "../../src/screens/experience/blocks";
import { readPages } from "../../src/screens/experience/flow";
import { enDesigner } from "../../src/i18n/en/designer";
import { heDesigner } from "../../src/i18n/he/designer";

const BASE = `product:
  name: A
  manufacturer: M
  version: 1.0.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
files: [a/]
`;
const rawOf = (text: string) => new YamlDoc(text).toJS() as Record<string, unknown>;
const get = (text: string) => (p: (string | number)[]) => new YamlDoc(text).get(p);

describe("D1: new content is written in the language of the project", () => {
  it("takes the default language from ui.languages, then product.language, then English", () => {
    expect(projectLanguages(get(`${BASE}ui:\n  languages: [he, en]\n`))).toEqual(["he", "en"]);
    expect(projectLanguages(get(BASE.replace("version: 1.0.0", "version: 1.0.0\n  language: 1037")))).toEqual(["he"]);
    expect(projectLanguages(get(BASE))).toEqual(["en"]);
  });

  it("has Hebrew seed texts for a Hebrew project, English for any other language", () => {
    expect(seedTexts("he").text).toBe("טקסט חדש");
    expect(seedTexts("he-IL").page).toBe("מסך חדש");
    expect(seedTexts("en").text).toBe("New text");
    expect(seedTexts("de").text).toBe("New text");
  });

  it("writes no invented image file, no unknown action and no empty column", () => {
    const text = { text: "T", field: "F", heading: "G", link: "L", action: "A" };
    expect(newBlockValue({ id: "image", kind: "image", simple: true }, text, "X")).toEqual({ image: "" });
    expect(newBlockValue({ id: "action", kind: "action", simple: true }, text, "X")).toEqual({ action: { label: "A" } });
    expect(newBlockValue({ id: "columns", kind: "columns", simple: true, columnCount: 2 }, text, "X")).toEqual({ columns: [[{ text: "T" }], [{ text: "T" }]] });
    expect((newBlockValue({ id: "columns-3", kind: "columns", simple: false, columnCount: 3 }, text, "X").columns as unknown[][]).every((c) => c.length === 1)).toBe(true);
  });

  it("gives the built-in default of a screen in the default language, with the placeholders kept", () => {
    const m = readScreenModel(rawOf(BASE), "welcome");
    expect(builtInTexts(m, "en").title).toBe("Welcome to %PRODUCT% Setup");
    expect(builtInTexts(m, "he").title).toBe("ברוכים הבאים להתקנת %PRODUCT%");
    expect(builtInTexts(readScreenModel(rawOf(BASE), "ready"), "en").buttons.next).toBe("Install");
    expect(builtInTexts(m, "en").buttons.next).toBe("Next");
  });
});

describe("D2: a text key is created with the default value and the translation", () => {
  it("adds texts.<key> as a map and keeps the text of the other languages", () => {
    const text = `${BASE}pages:\n  - id: p\n    title: P\n    blocks:\n      - text: Hello\n`;
    const doc = new YamlDoc(text);
    const out = applyEdits(text, addTextEntryEdits(doc, "hello", { en: "Hello", he: "שלום" }));
    const back = rawOf(out);
    expect(back.texts).toEqual({ hello: { en: "Hello", he: "שלום" } });
    expect(keyRef("hello")).toBe("${text:hello}");
    expect(baseCulture("he-IL")).toBe("he");
  });
});

describe("D10: the selection bar stays inside the canvas", () => {
  const bounds = { w: 600, h: 500 };
  const bar = { w: 300, h: 28 };
  it("goes above the element, and flips below when there is no room above", () => {
    expect(placeBar({ l: 50, t: 100, w: 200, h: 40 }, bar, bounds, false)).toEqual({ left: 50, top: 100 - 28 - 4 });
    expect(placeBar({ l: 50, t: 10, w: 200, h: 40 }, bar, bounds, false).top).toBe(10 + 40 + 4);
  });
  it("sits inside the element when there is no room above or below", () => {
    expect(placeBar({ l: 0, t: 5, w: 600, h: 490 }, bar, bounds, false).top).toBe(5);
  });
  it("shifts left so a bar of a footer button at the edge is not clipped, in both directions of writing", () => {
    expect(placeBar({ l: 500, t: 300, w: 80, h: 32 }, bar, bounds, false).left).toBe(300);
    expect(placeBar({ l: 10, t: 300, w: 80, h: 32 }, bar, bounds, true).left).toBe(0);
    // Right to left starts at the inline end of the element (its right edge).
    expect(placeBar({ l: 100, t: 300, w: 400, h: 32 }, bar, bounds, true).left).toBe(200);
  });
});

describe("D8: a drop anywhere on the window lands at the nearest place of the top level list", () => {
  const R = (left: number, top: number, right: number, bottom: number): Rect => ({ left, top, right, bottom });
  const m: ScreenModel = readScreenModel(rawOf(`${BASE}ui:\n  screens:\n    folder:\n      blocks:\n        - part: folderPicker\n        - text: After\n`), "folder");
  const geo: Geometry = {
    containers: new Map([[m.blocksPath.join("."), R(40, 300, 600, 420)]]),
    hit: new Map(),
    blocks: new Map(m.nodes.map((n, i) => [n.key, R(40, 300 + i * 60, 600, 350 + i * 60)] as [string, Rect])),
    window: R(0, 0, 640, 544),
  };
  it("inserts at the start when the pointer is over the fixed header, and at the end over the footer", () => {
    const over = findDrop(m, geo, 300, 40, { kind: "text" })!;
    expect(over.container.key).toBe(m.blocksPath.join("."));
    expect(over.index).toBe(0);
    expect(over.line).toBeDefined();
    expect(findDrop(m, geo, 300, 520, { kind: "text" })!.index).toBe(m.nodes.length);
  });
  it("says nothing takes it only outside the window", () => {
    expect(findDrop(m, geo, 700, 40, { kind: "text" })).toBeNull();
  });
});

describe("D7: footer sides", () => {
  const MODEL = `${BASE}ui:\n  screens:\n    ready:\n      buttons:\n        - { button: back }\n        - { id: help, text: Help, action: { open: "https://x.y" } }\n        - { button: next }\n        - { button: cancel }\n`;
  const model = readScreenModel(rawOf(MODEL), "ready");
  const apply = (b: ReturnType<typeof moveButtonToSide>) => applyEdits(MODEL, b(new YamlDoc(MODEL)));
  it("moves a custom button and sets its side in one edit", () => {
    const out = rawOf(apply(moveButtonToSide(model, 1, 0, "start")));
    const list = (out.ui as { screens: { ready: { buttons: Record<string, unknown>[] } } }).screens.ready.buttons;
    expect(list[0]).toMatchObject({ id: "help", side: "start" });
    expect(list.map((b) => b.button ?? b.id)).toEqual(["help", "back", "next", "cancel"]);
  });
  it("takes the side out when it goes back to the end (the default)", () => {
    const start = MODEL.replace("action: { open: \"https://x.y\" } }", "action: { open: \"https://x.y\" }, side: start }");
    const m2 = readScreenModel(rawOf(start), "ready");
    const out = applyEdits(start, setButtonSide(m2, m2.buttons[1]!, "end")(new YamlDoc(start)));
    expect(out).not.toContain("side:");
  });

  it("finds the side and the place of a drop on the footer from the pointer", () => {
    const footer = document.createElement("div");
    const box = (el: HTMLElement, l: number, r: number) => (el.getBoundingClientRect = () => ({ left: l, right: r, top: 0, bottom: 30, width: r - l, height: 30, x: l, y: 0, toJSON: () => ({}) }) as DOMRect);
    box(footer, 0, 600);
    const add = (key: string, l: number, r: number) => {
      const b = document.createElement("div");
      b.setAttribute("data-button-path", key);
      box(b, l, r);
      footer.appendChild(b);
    };
    add("ui.screens.ready.buttons.0", 300, 400);
    add("ui.screens.ready.buttons.1", 420, 520);
    add("ui.screens.ready.buttons.2", 520, 590);
    const items = readScreenModel(rawOf(MODEL), "ready").buttons;
    // On the left half: the start side, which has no button yet: the line is at the start of the footer.
    const left = footerDropAt(footer, items, false, 40, "help");
    expect(left.side).toBe("start");
    expect(left.index).toBe(0);
    // Right of the first end button: after it.
    const right = footerDropAt(footer, items, false, 450, "help");
    expect(right.side).toBe("end");
    expect(right.index).toBe(1);
    // Forced to the end side (a standard button).
    expect(footerDropAt(footer, items, false, 40, "help", "end").side).toBe("end");
  });
});

describe("D12: the launch option of the finish screen", () => {
  it("is part of the screen only with ui.launchAfterInstall, which the canvas passes as launchApp", async () => {
    const { InstallerReplica } = await import("../../src/designer/replica");
    const { render } = await import("@testing-library/react");
    const { createElement } = await import("react");
    const m = readScreenModel(rawOf(BASE), "finish");
    const draw = (launchApp?: boolean) => render(createElement(InstallerReplica, { screen: m, product: { name: "A", version: "1.0.0" }, launchApp })).container;
    expect(draw().textContent).not.toContain("Launch A");
    expect(draw(true).textContent).toContain("Launch A");
  });
});

describe("D15: the Test UI request", () => {
  it("waits for the designer when it is not on the screen yet", () => {
    requestPreview();
    expect(previewPending()).toBe(true);
    let opened = 0;
    const stop = listenForPreview(() => opened++);
    expect(opened).toBe(1);
    expect(previewPending()).toBe(false);
    requestPreview();
    expect(opened).toBe(2);
    stop();
  });
});

describe("D13 and D14: Hebrew wording", () => {
  const values = Object.entries(heDesigner) as [string, string][];
  it("keeps the same keys in both languages", () => {
    expect(Object.keys(heDesigner).sort()).toEqual(Object.keys(enDesigner).sort());
  });
  it("uses the gender neutral plural or a verbal noun, never the masculine singular imperative", () => {
    const singular = /(^|[\s(])(הוסף|בחר|פתח|הסתר|הצג|הזז|מחק|צמצם|הקלד|הנח|גרור|שנה|לחץ|השתמש|הפעל|כבה|הדלק|סמן|ערוך)(?=[\s.,:;]|$)/;
    const bad = values.filter(([, v]) => singular.test(v)).map(([k, v]) => `${k}: ${v}`);
    expect(bad).toEqual([]);
  });
  it("does not leave an impersonal present as the style of an instruction in the toolbox and the keyboard help", () => {
    expect(heDesigner["designer.toolbox.hint"]).toMatch(/^גררו/);
    expect(heDesigner["designer.drag.instructions"]).toContain("לחצו על רווח");
  });
  it("isolates the Latin conditions and extensions that sit in a Hebrew sentence", () => {
    expect(heDesigner["designer.help.when"]).toContain("\u2066DB_AUTH");
    expect(heDesigner["designer.props.licenseFile"]).toContain("\u2066.rtf\u2069");
    // The old label put the dot after the extension, which reads ".rtf" wrong.
    expect(heDesigner["designer.props.licenseFile"]).not.toMatch(/rtf\./);
  });
  it("has the palette of the page model", () => {
    const pageModel = readPageModel(readPages(rawOf(`${BASE}pages:\n  - id: p\n    title: P\n    blocks:\n      - text: A\n`))[0]!);
    expect(paletteFor(pageModel, false).length).toBeGreaterThan(5);
  });
});
