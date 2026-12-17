// Built-in elements as ordinary ones. "Launch the program" and the built-in texts of the welcome screen are drawn by the installer itself; these edits
// turn them into what a person would have written by hand: a check box field with a translatable caption and an action rule, or a text block bound to a
// `texts` key that holds the built-in text in every language of the project. Every function returns a builder for `store.edit` (one edit, one undo).
import { composeEdits, type TextEdit, type YamlDoc } from "../doc/yamlDoc";
import { actionsPath } from "../screens/experience/actions";
import { insertBlock, materialize } from "../screens/experience/blockEdits";
import { flatten, isHeroPart, usedFieldIds, type BlockNode, type Drop, type PartName, type Path, type ScreenModel } from "../screens/experience/blocks";
import { LAUNCH_PATH, type LaunchState } from "./launch";
import { builtInByKey, replicaStrings, stripMnemonic, type ReplicaLang } from "./replica";
import { addTextEntryEdits, baseCulture, keyRef, wholeKey } from "./textKeys";

type Builder = (doc: YamlDoc) => TextEdit[];
type Step = (doc: YamlDoc) => TextEdit[];

const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);

/** The replica language (the native tables exist in English and Hebrew) of a project culture such as `he-IL`; any other culture reads English. */
export const replicaLang = (culture: string): ReplicaLang => (baseCulture(culture) === "he" ? "he" : "en");

/** A name that no entry of `taken` uses: `base`, then `base_2`, `base_3`... */
export function uniqueName(base: string, taken: Iterable<string>): string {
  const used = new Set(taken);
  if (!used.has(base)) return base;
  for (let n = 2; ; n++) if (!used.has(`${base}_${n}`)) return `${base}_${n}`;
}

/** What a built-in text becomes when it is written into the project: the placeholders the project knows (`[ProductName]`) in place of the native ones. */
export interface OrdinaryText {
  text: string;
  /** False when the text needs a value only the native UI has (the old version, the install folder, the error code): it cannot be an ordinary text. */
  ok: boolean;
}

/** The text of a native string in `lang` as a project text. `%NEXT%`, `%BACK%` and `%CANCEL%` become the labels of those buttons in that language. */
export function ordinaryText(native: string, lang: ReplicaLang): OrdinaryText {
  const S = replicaStrings(lang);
  const label = (s: string) => stripMnemonic(s);
  const text = native
    .split("%PRODUCT%").join("[ProductName]")
    .split("%VERSION%").join("[ProductVersion]")
    .split("%NEXT%").join(label(S.next))
    .split("%BACK%").join(label(S.back))
    .split("%CANCEL%").join(label(S.cancel));
  return { text, ok: !/%(OLD|DIR|CODE|MANUFACTURER|1)%?/.test(text) };
}

/** `texts.<key>` for every language of the project: `make` gives the text of each (the key of the entry is the culture as the project lists it). */
export function entryFor(languages: readonly string[], make: (lang: ReplicaLang, culture: string) => string): Record<string, string> {
  const out: Record<string, string> = {};
  for (const culture of languages) out[culture] = make(replicaLang(culture), culture);
  return out;
}

// ------------------------------------------------------------------ launch the program

/** The built-in caption of the launch check box in `lang`: "Launch [ProductName]". */
export const launchCaption = (lang: ReplicaLang): string => ordinaryText(builtInByKey(lang)["Eui.Launch"] ?? "", lang).text;

export interface LaunchOrdinary {
  /** The check box block (`{ field: {...} }`). */
  block: Record<string, unknown>;
  /** The rule that starts the program (`on: next`). */
  rule: Record<string, unknown>;
}

/**
 * The ordinary form of "launch the program after install" (docs/ui-blocks.md): a check box field whose caption is a text key, and a finish rule
 * that runs the program when it is ticked. `caption` is a `${text:key}` reference (or a plain text).
 */
export function launchOrdinary(a: { path: string; id: string; caption: string; checked: boolean; when?: string }): LaunchOrdinary {
  const field: Record<string, unknown> = { id: a.id, type: "checkbox", label: a.caption };
  if (a.checked) field.default = true;
  if (a.when) field.when = a.when;
  return { block: { field }, rule: { on: "next", when: `${a.id} = "1"`, run: a.path } };
}

/** The `texts` key of the caption of a new project and the finish screen of its ordinary form; the wizard writes these. */
export const LAUNCH_TEXT_KEY = "launch_app";
export const LAUNCH_FIELD_ID = "LAUNCH_APP";

/** The ordinary launch setup for a new project: the `texts` entry (a caption for every language) and the finish screen (default layout with the check box, and its rule). */
export function newProjectLaunch(exe: string, languages: readonly string[] = ["en"]): { texts: Record<string, Record<string, string>>; finish: Record<string, unknown> } {
  const { block, rule } = launchOrdinary({ path: exe, id: LAUNCH_FIELD_ID, caption: keyRef(LAUNCH_TEXT_KEY), checked: true });
  return {
    texts: { [LAUNCH_TEXT_KEY]: entryFor(languages, (l) => launchCaption(l)) },
    finish: { blocks: [{ part: "resultMessage" }, block], actions: [rule] },
  };
}

/** Where the launch check box can be converted: the finish screen, with the setting written. */
export function canConvertLaunch(model: ScreenModel, launch: LaunchState): boolean {
  return model.screen === "finish" && launch.path !== "";
}

/**
 * Turns `ui.launchAfterInstall` and the `launchApp` part into the ordinary form, as one edit: a text key for the caption (a value for every language), the check
 * box in the place of the part (or at the end when the layout has none), the finish rule, and the old key goes. `node` is the `launchApp` part, when the layout has it.
 */
export function convertLaunch(model: ScreenModel, node: BlockNode | undefined, languages: readonly string[], launch: LaunchState): Builder {
  return (d) => {
    const taken = textKeys(d);
    const own = launch.text !== "" ? wholeKey(launch.text) : undefined;
    const key = own ?? uniqueName(LAUNCH_TEXT_KEY, taken);
    const id = uniqueName(LAUNCH_FIELD_ID, usedFieldIds(d.toJS() as Record<string, unknown>));
    const caption = own ? launch.text : keyRef(key);
    const entry = entryFor(languages, (l) => (launch.text !== "" ? launch.text : launchCaption(l)));
    const { block, rule } = launchOrdinary({ path: launch.path, id, caption, checked: launch.checked, when: launch.when });
    const at = actionsPath(model);
    const steps: Step[] = [...materialize(model)];
    if (own === undefined) steps.push((x) => addTextEntryEdits(x, key, entry));
    steps.push((x) => (node ? x.replace(node.path, block) : x.insertItem(model.blocksPath, block)));
    steps.push((x) => (x.has(at) ? x.insertItem(at, rule) : x.set(at, [rule])));
    steps.push((x) => (x.has(LAUNCH_PATH) ? x.remove(LAUNCH_PATH, false) : []));
    return composeEdits(d.text, steps);
  };
}

/**
 * The toolbox and the screen's "Add" button: a new "launch the program" check box is the ordinary form from the start, so everything about it (caption,
 * translations, checked state, rule) is edited like any other element. `path` is the program to start (the first shortcut target, or empty until the person says).
 */
export function addOrdinaryLaunch(model: ScreenModel, at: Drop, languages: readonly string[], path: string): Builder {
  return (d) => {
    const key = uniqueName(LAUNCH_TEXT_KEY, textKeys(d));
    const id = uniqueName(LAUNCH_FIELD_ID, usedFieldIds(d.toJS() as Record<string, unknown>));
    const { block, rule } = launchOrdinary({ path, id, caption: keyRef(key), checked: true });
    const actions = actionsPath(model);
    const entry = entryFor(languages, (l) => launchCaption(l));
    return composeEdits(d.text, [insertBlock(model, block, at), (x) => addTextEntryEdits(x, key, entry), (x) => (x.has(actions) ? x.insertItem(actions, rule) : x.set(actions, [rule]))]);
  };
}

const textKeys = (d: YamlDoc): string[] => {
  const t = d.get(["texts"]);
  return isObj(t) ? Object.keys(t) : [];
};

// ------------------------------------------------------------------ built-in texts

/** The parts of the welcome flow that are a text of the installer: the block they become, and the look they keep (the sizes of the native hero, in points). */
interface TextPartPlan {
  /** The `ui.strings` key of the built-in text. */
  euiKey: string;
  /** The `texts` key written. */
  key: string;
  appearance: Record<string, unknown>;
}

const TEXT_PARTS: Partial<Record<PartName, TextPartPlan>> = {
  title: { euiKey: "Eui.WelcomeTitle", key: "welcome_title", appearance: { size: 21, weight: "semibold" } },
  subtitle: { euiKey: "Eui.WelcomeText", key: "welcome_text", appearance: { size: 11.25 } },
  hint: { euiKey: "Eui.WelcomeHint", key: "welcome_hint", appearance: { size: 9.75, color: "dim" } },
};

/** The built-in text of a welcome part in every language of the project as ordinary texts, or `undefined` when the part is not one that can be made the user's own. */
export function builtinTextPlan(model: ScreenModel, node: BlockNode, languages: readonly string[]): { key: string; entry: Record<string, string> } | undefined {
  if (model.screen !== "welcome" || node.kind !== "part" || node.part === undefined) return undefined;
  const plan = TEXT_PARTS[node.part];
  if (!plan) return undefined;
  const parts = languages.map((c) => ordinaryText(builtInByKey(replicaLang(c))[plan.euiKey] ?? "", replicaLang(c)));
  if (parts.some((p) => !p.ok || p.text === "")) return undefined;
  return { key: plan.key, entry: entryFor(languages, (l) => ordinaryText(builtInByKey(l)[plan.euiKey] ?? "", l).text) };
}

/** Parts that stay built-in because they show something only the installer knows while it runs (the summary, the result, the progress, the old version, the error). */
export const DYNAMIC_PARTS: readonly PartName[] = ["summary", "resultMessage", "progressStatus", "upgradeNotice", "errorDetails"];

/**
 * Replaces a welcome part (`title`, `subtitle` or `hint`) with a text block bound to a new `texts` key that holds the built-in text in every language,
 * as one edit. The look (size, weight, color) of the native line is written as the block's `appearance`.
 */
export function convertTextPart(model: ScreenModel, node: BlockNode, languages: readonly string[]): Builder | undefined {
  const plan = node.part === undefined ? undefined : TEXT_PARTS[node.part];
  const text = builtinTextPlan(model, node, languages);
  // A welcome list that names no hero part gets all four back (native rule): the last one cannot go.
  if (!plan || !text || flatten(model).filter((n) => isHeroPart(n.part)).length < 2) return undefined;
  return (d) => {
    const key = uniqueName(text.key, textKeys(d));
    const block: Record<string, unknown> = { text: keyRef(key), appearance: { ...plan.appearance } };
    const steps: Step[] = [...materialize(model), (x) => addTextEntryEdits(x, key, text.entry), (x) => x.replace(node.path as Path, block)];
    return composeEdits(d.text, steps);
  };
}

/**
 * The title or the subtitle of a standard screen (the lines under the window caption) as a text of the project: `ui.screens.<name>.title` or `description`
 * becomes a reference to a new `texts` key that holds the built-in text in every language. `euiKey` is the built-in string (`Eui.ReadyTitle`).
 */
export function convertScreenText(model: ScreenModel, which: "title" | "description", euiKey: string, languages: readonly string[]): Builder | undefined {
  if (model.screen === "custom") return undefined;
  const made = languages.map((c) => ordinaryText(builtInByKey(replicaLang(c))[euiKey] ?? "", replicaLang(c)));
  if (made.length === 0 || made.some((m) => !m.ok || m.text === "")) return undefined;
  const entry = entryFor(languages, (l) => ordinaryText(builtInByKey(l)[euiKey] ?? "", l).text);
  return (d) => {
    const key = uniqueName(`${model.screen}_${which === "title" ? "title" : "subtitle"}`, textKeys(d));
    return composeEdits(d.text, [(x) => addTextEntryEdits(x, key, entry), (x) => x.set([...model.base, which], keyRef(key))]);
  };
}
