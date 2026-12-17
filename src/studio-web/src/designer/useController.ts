// What the designer does with a screen: add, move, duplicate, delete, select, in-place text edits. One controller per screen;
// every change is a YAML edit built by `screens/experience/blockEdits.ts` and sent through the store, so the document stays the truth.
import { createContext, useCallback, useContext, useEffect, useRef, useState, type RefObject } from "react";
import { str } from "../doc/model";
import { composeEdits } from "../doc/yamlDoc";
import { makeTextKey, textKeysOf } from "../state/references";
import { useStore, useStudio, useT } from "../state/context";
import { addButton as addButtonEdit, buttonKey, moveButton as moveButtonEdit, moveButtonToSide, removeButton as removeButtonEdit, setButtonHidden, setButtonSide, setButtonText } from "../screens/experience/buttonEdits";
import { MAX_BUTTONS, canDeleteButton, nextButtonId, whyNotHide, type ButtonItem } from "../screens/experience/buttons";
import { removeBlockWithRules } from "../screens/experience/actionEdits";
import { nextBlockId, readRules, targetIdsOf, type Rule } from "../screens/experience/actions";
import { duplicateValue, insertBlock, insertedPath, moveBlock, movedPath, removeBlock, resetScreen } from "../screens/experience/blockEdits";
import {
  containers as allContainers,
  findNode,
  flatten,
  isHeroPart,
  isRequiredPart,
  locate,
  newBlockValue,
  nextFieldId,
  paletteFor,
  readPageModel,
  readScreenModel,
  stepTarget,
  whyNot,
  type BlockNode,
  type Container,
  type Drop,
  type PaletteItem,
  type Path,
  type ScreenModel,
} from "../screens/experience/blocks";
import { useNames } from "./names";
import { addOrdinaryLaunch } from "./ordinary";
import { builtInByKey, builtInKeys, builtInTexts, type ReplicaLang } from "./replica";
import { builtinOf, type BuiltinId } from "./builtinParts";
import { seedLanguage, seedTexts, projectLanguages, type SeedTexts } from "./seed";
import { sessionOf } from "./session";
import { addTextEntryEdits, baseCulture, keyRef, wholeKey } from "./textKeys";
import type { EditorTarget } from "./types";
import type { TextHistory } from "./useTextHistory";
import type { FlowView } from "./whenEval";

export interface Controller {
  target: EditorTarget;
  model: ScreenModel;
  containers: Container[];
  /** The action rules of the screen, in order (none for a page that still has the old `fields:` and `actions:` lists). */
  rules: Rule[];
  advanced: boolean;
  palette: PaletteItem[];
  /** Key of the selected block; `null` selects the screen itself. */
  selected: string | null;
  selectedNode: BlockNode | undefined;
  /** The selected footer button (a button key is a path ending in `buttons.<n>`). */
  selectedButton: ButtonItem | undefined;
  /** The selected built-in part (title, subtitle, hint, logo...) of the screen, which is not a block. */
  selectedBuiltin: BuiltinId | undefined;
  /** The `ui.strings` key (`Eui.WelcomeTitle`) a built-in text part is bound to. */
  textKeyOf(id: BuiltinId): string | undefined;
  /** Opens the Translations page on a built-in text of the canvas language (`ui.strings.<culture>.<key>`). */
  openTranslations(key: string): void;
  history: TextHistory;
  /** The flow the canvas previews: a new install or an upgrade. */
  flowView: FlowView;
  stageRef: RefObject<HTMLDivElement | null>;
  /** The language the canvas shows (the replica has the native texts of `en` and `he`). */
  lang: ReplicaLang;
  setLang(lang: ReplicaLang): void;
  /** The languages of the project, the default first. */
  languages: string[];
  /** True when the canvas shows a language other than the project default, and the project has that language: a plain text edit then writes a translation. */
  translating: boolean;
  /** The seed texts of new content, in the default language of the project. */
  seed: SeedTexts;
  /** The built-in text of the screen (title, subtitle) or of a standard button in the default language of the project, for the default value of a new text key. */
  builtIn(kind: "title" | "description" | "back" | "next" | "cancel", lang?: string): string;
  /** Saves a text typed on the canvas language: a plain text stays plain, or becomes a text key with a translation when `translating`. */
  saveText(a: { path: Path; previous: string; value: string; optional: boolean; emptyValue?: string; button?: ButtonItem }): void;
  /** The culture under which the canvas language writes `ui.strings` (the project's culture for that language, else the language itself). */
  culture: string;
  /** The `ui.strings` of that culture, by key: they replace built-in texts of the window. */
  overrides: Record<string, string>;
  /** The built-in text of a window string (`Eui.ReadyProduct`) in the canvas language, placeholders left in. */
  builtInString(key: string): string;
  /** Writes (or, for an empty text, removes) the override of a built-in window text. */
  setOverride(key: string, value: string): void;
  /** Moves a plain text into a text key (default language value = the text). */
  translateNow(a: { path: Path; previous: string; button?: ButtonItem }): void;
  select(key: string | null, focus?: boolean): void;
  add(item: PaletteItem, to?: Drop): void;
  move(node: BlockNode, to: Drop): string;
  step(node: BlockNode, dir: -1 | 1): void;
  /** Moves a block into the neighbouring column, `dir` being the direction on screen (-1 left, 1 right). */
  sideways(node: BlockNode, dir: -1 | 1, rtl: boolean): void;
  moveTo(node: BlockNode, container: Container): string;
  remove(node: BlockNode): void;
  duplicate(node: BlockNode): void;
  reset(): void;
  canDelete(node: BlockNode): boolean;
  canDuplicate(node: BlockNode): boolean;
  /** Lists a block may be moved into (not its own), for the "Move to" menu. */
  destinations(node: BlockNode): Container[];
  /** The path of the text a title or description edit writes, and what it holds. */
  announce(message: string): void;
  announcement: string;
  /** Gives the keyboard focus to a block (after the document has caught up), or to the stage when `key` is null. */
  focusBlock(key: string | null, afterEdit?: boolean): void;
  /** Focuses the block now (for menus that give the focus back to their button when they close). */
  focusLater(key: string): void;
  /** Writes a text edit (in place or from the properties pane). */
  setText(path: Path, value: string, optional: boolean): void;
  blockName(n: BlockNode): string;
  // ---- footer buttons
  /** Moves a button one place along the footer (`dir` is the position in the list: -1 earlier, 1 later). */
  stepButton(item: ButtonItem, dir: -1 | 1): void;
  /** Moves a button to index `to` of the list. */
  moveButtonTo(item: ButtonItem, to: number): void;
  setButtonText(item: ButtonItem, text: string): void;
  /** Puts a custom button at the start or the end of the footer. */
  setButtonSide(item: ButtonItem, side: "start" | "end"): void;
  /** Moves a custom button to index `to` of the list and to a side of the footer (a drag across the footer). */
  moveButtonToSide(item: ButtonItem, to: number, side: "start" | "end"): void;
  /** Adds a custom button at index `at` of the list (a drag from the toolbox), at a side of the footer. */
  addButtonAt(at: number, side: "start" | "end"): void;
  toggleButtonHidden(item: ButtonItem): void;
  addButton(): void;
  removeButton(item: ButtonItem): void;
  canDeleteButton(item: ButtonItem): boolean;
  buttonName(item: ButtonItem): string;
}

export const ControllerContext = createContext<Controller | null>(null);
export function useController(): Controller {
  const c = useContext(ControllerContext);
  if (!c) throw new Error("ControllerContext is missing");
  return c;
}

const keyOf = (p: readonly (string | number)[]) => p.join(".");

export function useControllerState(target: EditorTarget, history: TextHistory, stageRef: RefObject<HTMLDivElement | null>, notify?: (message: string, onUndo?: () => void) => void, flowView: FlowView = "install"): Controller {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const names = useNames();
  const advanced = s.showAdvanced;
  const model: ScreenModel = target.kind === "page" ? readPageModel(target.page) : readScreenModel(s.project.raw, target.name);
  const all = allContainers(model);
  const rules = readRules(model, s.project.raw);
  const session = sessionOf(store);
  const targetKey = target.kind === "page" ? `page:${target.page.id}:${target.page.index}` : `std:${target.name}`;
  const [selected, setSelectedState] = useState<string | null>(() => session.selection.get(targetKey) ?? null);
  const setSelected = useCallback(
    (key: string | null) => {
      session.selection.set(targetKey, key);
      setSelectedState(key);
    },
    [session, targetKey],
  );
  const languages = projectLanguages((p) => s.doc.get(p));
  const defaultCulture = languages[0]!;
  const initialLang = (): ReplicaLang => (baseCulture(defaultCulture) === "he" ? "he" : baseCulture(defaultCulture) === "en" ? "en" : s.locale === "he" ? "he" : "en");
  const [lang, setLangState] = useState<ReplicaLang>(() => session.lang ?? initialLang());
  const setLang = useCallback(
    (l: ReplicaLang) => {
      session.lang = l;
      setLangState(l);
    },
    [session],
  );
  const canvasCulture = languages.find((l) => baseCulture(l) === lang);
  const translating = languages.length > 1 && canvasCulture !== undefined && baseCulture(defaultCulture) !== lang;
  const seed = seedTexts(seedLanguage((p) => s.doc.get(p), s.locale));
  const [announcement, setAnnouncement] = useState("");
  const flip = useRef(false);
  // The block that should get the keyboard focus; `base` is the document text when it was asked for, when the focus waits for an edit to land.
  const pendingFocus = useRef<{ key: string | null; base?: string; until: number } | undefined>(undefined);
  const textRef = useRef(s.text);
  textRef.current = s.text;
  const selectedNode = selected ? findNode(model, selected) : undefined;
  const selectedButton = selected ? model.buttons.find((b) => b.key === selected) : undefined;
  const selectedBuiltin = builtinOf(selected);
  const screenKeys = builtInKeys(model);
  const textKeyOf = (id: BuiltinId): string | undefined => (id === "title" ? screenKeys.title : id === "subtitle" ? screenKeys.subtitle : id === "hint" && model.screen === "welcome" ? "Eui.WelcomeHint" : undefined);

  const announce = useCallback((message: string) => {
    flip.current = !flip.current;
    setAnnouncement(message + (flip.current ? "​" : ""));
  }, []);

  const [, setFocusTick] = useState(0);
  const focusBlock = useCallback((key: string | null, afterEdit = false) => {
    pendingFocus.current = { key, base: afterEdit ? textRef.current : undefined, until: Date.now() + 2000 };
    // A render is needed for the effect below to run, also when nothing else changed (a cancelled edit).
    setFocusTick((n) => n + 1);
  }, []);
  // After every render: the block that should have the focus gets it as soon as its element exists.
  useEffect(() => {
    const pending = pendingFocus.current;
    if (pending === undefined) return;
    // An edit that has not come back from the host yet still shows the old layout: wait for it, so the focus does not go to a block that is about to go.
    if (pending.base !== undefined && textRef.current === pending.base && Date.now() < pending.until) return;
    const k = pending.key;
    const stage = stageRef.current;
    if (!stage) return;
    // Never take the focus from an in-place editor: it gives it back when it ends.
    if (document.activeElement instanceof HTMLTextAreaElement && document.activeElement.closest("[data-designer-chrome]")) {
      pendingFocus.current = undefined;
      return;
    }
    if (k === null) {
      stage.focus({ preventScroll: true });
      pendingFocus.current = undefined;
      return;
    }
    const el = stage.querySelector<HTMLElement>(`[data-block-path="${CSS.escape(k)}"], [data-button-path="${CSS.escape(k)}"]`);
    if (el) {
      el.focus({ preventScroll: true });
      el.scrollIntoView?.({ block: "nearest", inline: "nearest" });
      pendingFocus.current = undefined;
    }
  });

  const focusLater = useCallback(
    (key: string) => {
      window.setTimeout(() => stageRef.current?.querySelector<HTMLElement>(`[data-block-path="${CSS.escape(key)}"], [data-button-path="${CSS.escape(key)}"]`)?.focus(), 60);
    },
    [stageRef],
  );

  const select = useCallback(
    (key: string | null, focus = false) => {
      setSelected(key);
      // A built-in part has no element that takes the focus: the stage keeps it.
      if (focus) focusBlock(builtinOf(key) ? null : key);
    },
    [focusBlock, setSelected],
  );

  const containerOf = (p: Path) => all.find((x) => x.key === keyOf(p));
  // A welcome list that names no hero part gets all four, so the last one cannot be taken out (it would bring the others back).
  const lastHero = (n: BlockNode) => isHeroPart(n.part) && flatten(model).filter((x) => isHeroPart(x.part)).length === 1;
  const canDelete = (n: BlockNode) => !isRequiredPart(model, n) && !lastHero(n) && !(model.nodes.length === 1 && model.nodes[0] === n);
  const canDuplicate = (n: BlockNode) => n.kind !== "part" && !n.virtual;

  const add = (item: PaletteItem, to?: Drop) => {
    const label = names.itemLabel(item);
    const placement = { kind: item.kind, part: item.part };
    const endOfScreen: Drop = { container: model.blocksPath, index: model.nodes.length };
    let at = to;
    if (!at) {
      const sel = selectedNode ? locate(model, selectedNode) : undefined;
      at = sel ? { container: sel.container.path, index: sel.index + 1 } : endOfScreen;
      const c = containerOf(at.container);
      if (c && whyNot(model, placement, c)) at = endOfScreen;
    }
    const c = containerOf(at.container) ?? all[0]!;
    if (whyNot(model, placement, c)) {
      announce(t("blocks.announce.refused", { name: label }));
      return;
    }
    history.boundary();
    const value = newBlockValue(item, { text: seed.text, field: seed.field, heading: seed.group, headingText: seed.heading, link: seed.link, action: seed.action, button: seed.button, callout: seed.callout, item: seed.item }, nextFieldId(s.project.raw), nextBlockId(model, "button"));
    // "Launch the program" is added as the ordinary form (a check box, a text key and a finish rule), not as the special part.
    if (item.part === "launchApp" && model.screen === "finish") {
      const shortcut = (Array.isArray(s.project.raw.shortcuts) ? s.project.raw.shortcuts : []).map((x: unknown) => str((x as Record<string, unknown> | null)?.target)).find((x) => x !== "");
      store.edit(addOrdinaryLaunch(model, at, languages, shortcut ?? ""));
    } else store.edit(insertBlock(model, value, at));
    const key = keyOf(insertedPath(at));
    setSelected(key);
    focusBlock(key, true);
    announce(t("blocks.announce.added", { name: label, n: at.index + 1 }));
  };

  const move = (n: BlockNode, to: Drop) => {
    history.boundary();
    store.edit(moveBlock(model, n, to));
    const path = movedPath(n.path, to);
    const key = keyOf(path);
    setSelected(key);
    focusBlock(key, true);
    const c = containerOf(to.container);
    const same = keyOf(n.path.slice(0, -1)) === keyOf(to.container);
    const total = (c?.nodes.length ?? 0) + (same ? 0 : 1);
    const where = c?.owner ? names.blockName(c.owner) : t("designer.screenLevel");
    announce(t("designer.announce.moved", { name: names.blockName(n), n: (path[path.length - 1] as number) + 1, total, where }));
    return key;
  };

  const step = (n: BlockNode, dir: -1 | 1) => {
    const to = stepTarget(model, n, dir);
    if (!to) {
      announce(t("blocks.announce.edge", { name: names.blockName(n) }));
      return;
    }
    move(n, to);
  };

  const sideways = (n: BlockNode, dir: -1 | 1, rtl: boolean) => {
    const at = locate(model, n);
    const owner = at?.container.owner;
    if (!at || owner?.kind !== "columns" || at.container.column === undefined) {
      announce(t("blocks.announce.edge", { name: names.blockName(n) }));
      return;
    }
    // Column 0 is on the right in a right to left screen.
    const next = at.container.column + (rtl ? -dir : dir);
    const c = all.find((x) => x.key === keyOf([...owner.path, "columns", next]));
    if (!c || whyNot(model, { kind: n.kind, part: n.part, node: n }, c)) {
      announce(t("blocks.announce.edge", { name: names.blockName(n) }));
      return;
    }
    move(n, { container: c.path, index: Math.min(at.index, c.nodes.length) });
  };

  const destinations = (n: BlockNode): Container[] => {
    const at = locate(model, n);
    return all.filter((c) => !whyNot(model, { kind: n.kind, part: n.part, node: n }, c) && !(at && at.container.key === c.key));
  };

  const moveTo = (n: BlockNode, c: Container) => move(n, { container: c.path, index: c.nodes.length });

  const remove = (n: BlockNode) => {
    const name = names.blockName(n);
    if (!canDelete(n)) {
      announce(isRequiredPart(model, n) ? t("designer.announce.locked", { name }) : lastHero(n) ? t("designer.announce.heroLast") : t("blocks.lastOne"));
      return;
    }
    history.boundary();
    const at = locate(model, n);
    // The rules that name the block (or a block inside it) as their target go with it, in the same edit.
    const gone = removeBlockWithRules(model, rules, targetIdsOf(n), removeBlock(model, n));
    store.edit(gone.builder);
    // The next sibling takes the place of the deleted block, else the previous one, else the screen is selected.
    let key: string | null = null;
    if (at && at.container.nodes.length > 1) key = keyOf([...at.container.path, at.index + 1 < at.container.nodes.length ? at.index : at.index - 1]);
    else if (at?.container.owner) key = at.container.owner.key;
    setSelected(key);
    focusBlock(key, true);
    announce(gone.removed > 0 ? t("designer.actions.announce.deletedWithRules", { name, n: gone.removed }) : t("blocks.announce.deleted", { name }));
  };

  const duplicate = (n: BlockNode) => {
    const at = locate(model, n);
    if (!at || !canDuplicate(n)) return;
    history.boundary();
    const drop: Drop = { container: at.container.path, index: at.index + 1 };
    store.edit(insertBlock(model, duplicateValue(n.raw, s.project.raw), drop));
    const key = keyOf(insertedPath(drop));
    setSelected(key);
    focusBlock(key, true);
    announce(t("designer.announce.duplicated", { name: names.blockName(n), n: drop.index + 1 }));
  };

  const reset = () => {
    history.boundary();
    store.edit(resetScreen(model));
    setSelected(null);
    announce(t("blocks.announce.reset"));
  };

  const setText = (path: Path, value: string, optional: boolean) => {
    history.boundary();
    store.setField(path, value, { removeWhenEmpty: optional });
  };

  const builtIn = (kind: "title" | "description" | "back" | "next" | "cancel", forLang?: string): string => {
    const l: ReplicaLang = baseCulture(forLang ?? defaultCulture) === "he" ? "he" : "en";
    const b = builtInTexts(model, l);
    return kind === "title" ? b.title : kind === "description" ? b.description : b.buttons[kind];
  };
  /** Writes `texts.<key>` and puts the reference where the plain text was, as one edit (one undo). */
  const writeKey = (a: { path: Path; previous: string; button?: ButtonItem }, entry: Record<string, string>) => {
    const key = makeTextKey(a.previous || Object.values(entry)[0] || "", textKeysOf(s.doc));
    const ref = keyRef(key);
    history.boundary();
    store.edit((d) => composeEdits(d.text, [(x) => addTextEntryEdits(x, key, entry), (x) => (a.button ? setButtonText(model, a.button, ref)(x) : x.set(a.path, ref))]));
    return key;
  };
  const saveText: Controller["saveText"] = (a) => {
    const current = a.button ? a.button.text : str(s.doc.get(a.path));
    if (translating && canvasCulture && a.value !== "" && wholeKey(current) === undefined) {
      // The canvas shows another language than the default: the text typed there is a translation, the old text stays the default.
      const entry: Record<string, string> = {};
      if (a.previous !== "") entry[defaultCulture] = a.previous;
      entry[canvasCulture] = a.value;
      writeKey(a, entry);
      const message = t("designer.key.saved", { lang: t(`designer.key.lang.${lang}`) });
      announce(message);
      notify?.(message, () => history.undo());
      return;
    }
    if (a.button) {
      history.boundary();
      store.edit(setButtonText(model, a.button, a.value));
    } else if (a.value === "" && a.emptyValue !== undefined) setText(a.path, a.emptyValue, false);
    else setText(a.path, a.value, a.optional);
  };
  const culture = canvasCulture ?? lang;
  const overridesRaw = s.doc.get(["ui", "strings", culture]);
  const overrides: Record<string, string> = {};
  if (overridesRaw !== null && typeof overridesRaw === "object" && !Array.isArray(overridesRaw)) for (const [k, v] of Object.entries(overridesRaw as Record<string, unknown>)) if (typeof v === "string") overrides[k] = v;
  const builtInString = (key: string) => builtInByKey(lang)[key] ?? "";
  const setOverride = (key: string, value: string) => {
    const base: Path = ["ui", "strings"];
    const at: Path = [...base, culture, key];
    const had = s.doc.has(at);
    if (value === "" || value === builtInString(key)) {
      if (!had) return;
      history.boundary();
      store.edit((d) => d.remove(at));
      return;
    }
    if (had && overrides[key] === value) return;
    history.boundary();
    store.edit((d) => (d.has(at) ? d.set(at, value) : d.has([...base, culture]) ? d.insertKey([...base, culture], key, value) : d.has(base) ? d.insertKey(base, culture, { [key]: value }) : d.set(base, { [culture]: { [key]: value } })));
  };
  const translateNow: Controller["translateNow"] = (a) => {
    if (a.previous === "") return;
    const key = writeKey(a, { [defaultCulture]: a.previous });
    const message = t("designer.key.created", { key });
    announce(message);
    notify?.(message, () => history.undo());
  };

  // ---- footer buttons
  const buttonName = (item: ButtonItem) => (item.std ? t(`designer.button.std.${item.std}`) : item.text || item.id);
  const moveButtonTo = (item: ButtonItem, to: number) => {
    const total = model.buttons.length;
    if (to < 0 || to >= total || to === item.index) {
      announce(t("designer.announce.button.edge", { name: buttonName(item) }));
      return;
    }
    history.boundary();
    store.edit(moveButtonEdit(model, item.index, to));
    const key = buttonKey(model, to);
    setSelected(key);
    focusBlock(key, true);
    announce(t("designer.announce.button.moved", { name: buttonName(item), n: to + 1, total }));
  };
  const stepButton = (item: ButtonItem, dir: -1 | 1) => moveButtonTo(item, item.index + dir);
  const setButtonTextCtl = (item: ButtonItem, text: string) => {
    history.boundary();
    store.edit(setButtonText(model, item, text));
  };
  const setButtonSideCtl = (item: ButtonItem, side: "start" | "end") => {
    if (item.side === side) return;
    history.boundary();
    store.edit(setButtonSide(model, item, side));
    announce(t(side === "start" ? "designer.announce.button.sideStart" : "designer.announce.button.sideEnd", { name: buttonName(item) }));
  };
  const moveButtonToSideCtl = (item: ButtonItem, to: number, side: "start" | "end") => {
    if (item.std) return moveButtonTo(item, to);
    if (to === item.index && side === item.side) return;
    history.boundary();
    store.edit(moveButtonToSide(model, item.index, to, side));
    const key = buttonKey(model, to);
    setSelected(key);
    focusBlock(key, true);
    announce(t(side === "start" ? "designer.announce.button.sideStart" : "designer.announce.button.sideEnd", { name: buttonName(item) }));
  };
  const toggleButtonHidden = (item: ButtonItem) => {
    const why = whyNotHide(item);
    if (!item.hidden && why) {
      announce(t("designer.button.why.nextHidden"));
      return;
    }
    history.boundary();
    store.edit(setButtonHidden(model, item, !item.hidden));
    announce(t(item.hidden ? "designer.announce.button.shown" : "designer.announce.button.hidden", { name: buttonName(item) }));
  };
  const addButton = () => {
    if (model.buttons.length >= MAX_BUTTONS) {
      announce(t("designer.button.why.max"));
      return;
    }
    history.boundary();
    const id = nextButtonId(model.buttons);
    const at = selectedButton ? selectedButton.index + 1 : model.buttons.length;
    // The side is not written: the end of the footer is what a button gets without one.
    store.edit(addButtonEdit(model, { id, text: seed.button, action: { open: "https://example.com" } }, at));
    // The default list is written first when the screen had none, so a custom button lands at index `at` either way.
    const key = buttonKey(model, at);
    setSelected(key);
    focusBlock(key, true);
    announce(t("designer.announce.button.added", { name: seed.button, n: at + 1 }));
  };
  const addButtonAt = (at: number, side: "start" | "end") => {
    if (model.buttons.length >= MAX_BUTTONS) {
      announce(t("designer.button.why.max"));
      return;
    }
    history.boundary();
    const id = nextButtonId(model.buttons);
    const index = Math.min(Math.max(0, at), model.buttons.length);
    store.edit(addButtonEdit(model, { id, text: seed.button, action: { open: "https://example.com" }, ...(side === "start" ? { side } : {}) }, index));
    const key = buttonKey(model, index);
    setSelected(key);
    focusBlock(key, true);
    announce(t("designer.announce.button.added", { name: seed.button, n: index + 1 }));
  };
  const removeButton = (item: ButtonItem) => {
    if (!canDeleteButton(item)) {
      announce(t("designer.button.why.standardDelete"));
      return;
    }
    history.boundary();
    store.edit(removeButtonEdit(model, item));
    const next = model.buttons.length > 1 ? buttonKey(model, Math.max(0, item.index - 1)) : null;
    setSelected(next);
    focusBlock(next, true);
    announce(t("designer.announce.button.deleted", { name: buttonName(item) }));
  };

  return {
    target,
    model,
    containers: all,
    rules,
    advanced,
    palette: paletteFor(model, advanced),
    selected,
    selectedNode,
    selectedButton,
    selectedBuiltin,
    textKeyOf,
    openTranslations: (key) => store.navigatePage("texts", ["ui", "strings", culture, key]),
    history,
    stageRef,
    lang,
    setLang,
    languages,
    translating,
    seed,
    flowView,
    builtIn,
    saveText,
    translateNow,
    culture,
    overrides,
    builtInString,
    setOverride,
    select,
    add,
    move,
    step,
    sideways,
    moveTo,
    remove,
    duplicate,
    reset,
    canDelete,
    canDuplicate,
    destinations,
    announce,
    announcement,
    focusBlock,
    focusLater,
    setText,
    blockName: names.blockName,
    stepButton,
    moveButtonTo,
    setButtonText: setButtonTextCtl,
    toggleButtonHidden,
    setButtonSide: setButtonSideCtl,
    moveButtonToSide: moveButtonToSideCtl,
    addButtonAt,
    addButton,
    removeButton,
    canDeleteButton,
    buttonName,
  };
}
