import { imagePath } from "../../designer/useImages";
import { Button, Checkbox, Input, Radio, RadioGroup, Select, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { Add16Regular, Delete16Regular, FolderOpen16Regular, Image24Regular } from "@fluentui/react-icons";
import { useEffect, useRef, useState } from "react";
import { IMAGE_EXTENSIONS } from "../../host/client";
import { EmptyState } from "../../components/EmptyState";
import { FieldShell, HelpButton, TextField, pathKey, useDraft } from "../../components/fields";
import { IconButton } from "../../components/IconButton";
import { Advanced, Screen, Section } from "../../components/layout";
import { composeEdits, type PathSegment } from "../../doc/yamlDoc";
import type { StringKey } from "../../i18n";
import { useStore, useStudio, useT } from "../../state/context";
import { space, typeScale } from "../../theme/tokens";
import { LaunchProgramField } from "../../designer/LaunchFields";
import { sessionOf } from "../../designer/session";
import { AccentPreview, StylePreview } from "./StylePreview";
import { CellInput, Suggestions, str, useInstalledFiles } from "../system/kit";
import { useCommitDraft } from "../system/parts";
import { KNOWN_KEYS, KNOWN_TEXTS, LANGUAGES, languageLabel, languageOf, placeholdersDiffer, searchTexts } from "./languages";

const useStyles = makeStyles({
  option: { display: "flex", flexDirection: "column", gap: "2px" },
  optionNote: { ...typeScale.caption, color: tokens.colorNeutralForeground2 },
  fieldset: { border: "none", margin: 0, padding: 0, minWidth: 0 },
  legend: { padding: 0, fontWeight: 600, marginBlockEnd: space.s1 },
  logoRow: { display: "grid", gridTemplateColumns: "minmax(0, 1fr) 128px", gap: space.s4, alignItems: "end", "@media (max-width: 700px)": { gridTemplateColumns: "minmax(0, 1fr)" } },
  pathRow: { display: "flex", gap: space.s2, alignItems: "flex-end" },
  grow: { flexGrow: 1, minWidth: 0 },
  preview: { width: "96px", height: "96px", display: "grid", placeItems: "center", border: `1px solid ${tokens.colorNeutralStroke2}`, borderRadius: tokens.borderRadiusMedium, color: tokens.colorNeutralForeground3, overflow: "hidden" },
  previewImg: { maxWidth: "100%", maxHeight: "100%", objectFit: "contain" },
  accentRow: { display: "flex", gap: space.s3, alignItems: "flex-end" },
  swatch: { width: "32px", height: "32px", borderRadius: tokens.borderRadiusMedium, border: `1px solid ${tokens.colorNeutralStroke1}`, flexShrink: 0, backgroundColor: tokens.colorNeutralBackground3 },
  picker: { width: "40px", height: "32px", padding: 0, border: "none", background: "transparent", cursor: "pointer" },
  langGrid: { display: "grid", gridTemplateColumns: "repeat(auto-fill, minmax(220px, 1fr))", gap: `${space.s1} ${space.s4}` },
  note: { margin: 0, ...typeScale.body, color: tokens.colorNeutralForeground2, maxWidth: "70ch" },
  warn: { margin: 0, ...typeScale.body, color: tokens.colorPaletteRedForeground1 },
  table: { width: "100%", borderCollapse: "collapse", tableLayout: "fixed" },
  th: { textAlign: "start", ...typeScale.caption, color: tokens.colorNeutralForeground2, paddingBlock: space.s1, paddingInline: space.s1 },
  td: { paddingBlock: space.s1, paddingInline: space.s1, verticalAlign: "middle" },
  colLang: { width: "22%" },
  colKey: { width: "28%" },
  colAct: { width: "44px" },
  hits: { listStyle: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column", gap: "2px" },
  hit: { justifyContent: "flex-start", textAlign: "start", height: "auto", paddingBlock: space.s1 },
  hitText: { color: tokens.colorNeutralForeground2, marginInlineStart: space.s2 },
  row: { display: "flex", gap: space.s2, alignItems: "center", flexWrap: "wrap" },
  mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
  styleGrid: { display: "grid", gridTemplateColumns: "minmax(0, 1.7fr) minmax(0, 1fr) minmax(0, 1fr)", gap: space.s3, "@media (max-width: 900px)": { gridTemplateColumns: "minmax(0, 1fr)" } },
  styleCard: { display: "flex", flexDirection: "column", alignItems: "flex-start", gap: space.s2, padding: space.s3, border: `1px solid ${tokens.colorNeutralStroke2}`, borderRadius: tokens.borderRadiusMedium, backgroundColor: tokens.colorNeutralBackground1, minWidth: 0 },
  styleCardOn: { border: `2px solid ${tokens.colorBrandStroke1}`, padding: `calc(${space.s3} - 1px)`, backgroundColor: tokens.colorBrandBackground2 },
  thumbLabel: { ...typeScale.caption, color: tokens.colorNeutralForeground3 },
  logoThumb: { width: "128px", height: "96px", display: "grid", placeItems: "center", border: `1px solid ${tokens.colorNeutralStroke2}`, borderRadius: tokens.borderRadiusMedium, color: tokens.colorNeutralForeground3, overflow: "hidden", backgroundColor: tokens.colorNeutralBackground3 },
  logoSide: { display: "flex", flexDirection: "column", gap: space.s2, alignItems: "flex-start" },
  langList: { display: "flex", flexDirection: "column", alignItems: "stretch", gap: "0", width: "100%", border: `1px solid ${tokens.colorNeutralStroke2}`, borderRadius: tokens.borderRadiusMedium, maxWidth: "460px", overflow: "hidden" },
  langHead: { display: "grid", gridTemplateColumns: "minmax(0, 1fr) 96px", alignItems: "center", paddingInline: space.s3, paddingBlock: space.s1, backgroundColor: tokens.colorNeutralBackground3, ...typeScale.caption, color: tokens.colorNeutralForeground2 },
  langRow: { display: "grid", gridTemplateColumns: "minmax(0, 1fr) 96px", alignItems: "center", paddingInline: space.s3, borderTop: `1px solid ${tokens.colorNeutralStroke3}` },
  langRowOn: { backgroundColor: tokens.colorBrandBackground2 },
  langCenter: { display: "flex", justifyContent: "center" },
  count: { ...typeScale.caption, color: tokens.colorNeutralForeground2, fontWeight: 400, marginInlineStart: space.s2 },
});

type Style = "modern" | "classic" | "none";
const STYLES: ReadonlyArray<{ value: Style; title: StringKey; note: StringKey }> = [
  { value: "modern", title: "look.style.modern", note: "look.style.modernNote" },
  { value: "classic", title: "look.style.classic", note: "look.style.classicNote" },
  { value: "none", title: "look.style.none", note: "look.style.noneNote" },
];

/** The image file as a data URL, read by the server (the web UI cannot read project files). Undefined while loading or when it cannot be shown. */
function useImage(path: string | undefined): { url: string | undefined; failed: boolean } {
  const store = useStore();
  const [state, setState] = useState<{ url: string | undefined; failed: boolean }>({ url: undefined, failed: false });
  useEffect(() => {
    setState({ url: undefined, failed: false });
    const file = path ? imagePath(path, store.getState().doc.get(["assets"])) : undefined;
    if (!file) return;
    let live = true;
    const uri = store.getState().uri;
    store.client.rpc<{ mimeType: string; data: string } | null>("installo/readImage", { ...(uri ? { uri } : {}), path: file }).then(
      (r) => live && setState(r ? { url: `data:${r.mimeType};base64,${r.data}`, failed: false } : { url: undefined, failed: true }),
      () => live && setState({ url: undefined, failed: true }),
    );
    return () => {
      live = false;
    };
  }, [path, store]);
  return state;
}

const HEX = /^#[0-9A-Fa-f]{6}$/;

/** A colored square. The color is set through the style object (CSSOM), which a strict CSP allows. */
function Swatch({ color, label }: { color: string | undefined; label: string }) {
  const styles = useStyles();
  const ref = useRef<HTMLSpanElement>(null);
  useEffect(() => {
    if (!ref.current) return;
    if (color && HEX.test(color)) ref.current.style.setProperty("background-color", color);
    else ref.current.style.removeProperty("background-color");
  }, [color]);
  return <span ref={ref} className={styles.swatch} role="img" aria-label={label} />;
}

function StyleField() {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const { doc, project } = useStudio();
  const path: PathSegment[] = ["ui", "style"];
  const v = str(doc.get(path));
  const current: Style = v === "classic" || v === "none" ? v : "modern";
  const accentRaw = str(doc.get(["ui", "accent"]));
  const accent = HEX.test(accentRaw) ? accentRaw : undefined;
  const product = { name: project.product.name || "Acme", version: /^\d+(\.\d+){1,3}$/.test(project.product.version) ? project.product.version : "1.0.0" };
  return (
    <fieldset className={styles.fieldset} data-path={pathKey(path)} onFocus={() => store.setActivePath(path)}>
      <p className={styles.note}>{t("look.style.explain")}</p>
      <RadioGroup
        className={styles.styleGrid}
        value={current}
        aria-label={t("look.style")}
        onChange={(_, d) => store.edit((x) => (d.value === "modern" ? (x.has(path) ? x.remove(path) : []) : x.set(path, d.value)))}
      >
        {STYLES.map((s) => (
          <div key={s.value} className={mergeClasses(styles.styleCard, current === s.value && styles.styleCardOn)} data-style-card={s.value} data-selected={current === s.value ? "true" : undefined}>
            <StylePreview style={s.value} product={product} accent={accent} />
            <Radio
              value={s.value}
              label={
                <span className={styles.option}>
                  <span>{t(s.title)}</span>
                  <span className={styles.optionNote}>{t(s.note)}</span>
                </span>
              }
            />
          </div>
        ))}
      </RadioGroup>
    </fieldset>
  );
}

function LogoField() {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const d = useDraft(["ui", "logo"], true);
  const image = useImage(d.draft);
  const named = d.draft.trim() !== "";
  const label = image.url ? t("look.logoPreview") : image.failed ? t("look.logoFail") : t("look.logoNone");
  return (
    <div className={styles.logoRow}>
      <div className={styles.logoSide}>
        <div className={styles.pathRow} style={{ width: "100%" }}>
          <div className={styles.grow}>
            <TextField path={["ui", "logo"]} label={t("look.logo")} helpKey="help.ui.logo" hint={t("look.logoHint")} ltr placeholder="assets/logo.png" />
          </div>
          <IconButton appearance="outline" size="medium" label={t("common.browseFor", { name: t("look.logo") })} icon={<FolderOpen16Regular />} onClick={() => void store.client.pickFiles("file", false, IMAGE_EXTENSIONS).then((r) => r[0] && d.setNow(r[0]))} />
        </div>
        {image.failed && <p className={styles.warn} role="status">{t("look.logoFail")}</p>}
        {named && !image.failed && <p className={styles.note}>{t("look.logoShown")}</p>}
        {named && (
          <Button size="small" appearance="subtle" onClick={() => { sessionOf(store).step = "welcome"; store.navigatePage("experience"); }}>
            {t("look.logoOpen")}
          </Button>
        )}
      </div>
      <div className={styles.logoThumb} role="img" aria-label={label} data-logo-preview={image.url ? "ok" : image.failed ? "failed" : "none"}>
        {image.url ? <img className={styles.previewImg} src={image.url} alt="" /> : <Image24Regular />}
      </div>
    </div>
  );
}

function AccentField() {
  const t = useT();
  const styles = useStyles();
  const store = useStore();
  const d = useDraft(["ui", "accent"], true);
  const valid = HEX.test(d.draft.trim());
  const { project } = useStudio();
  const product = { name: project.product.name || "Acme", version: /^\d+(\.\d+){1,3}$/.test(project.product.version) ? project.product.version : "1.0.0" };
  return (
    <>
    <div className={styles.accentRow}>
      <TextField path={["ui", "accent"]} label={t("look.accent")} helpKey="help.ui.accent" hint={t("look.accentHint")} ltr placeholder="#0F6CBD" />
      <Swatch color={d.draft.trim()} label={valid ? t("look.accentSwatch", { color: d.draft.trim() }) : t("look.accentDefault")} />
      <input
        type="color"
        className={styles.picker}
        aria-label={t("look.accentPick")}
        value={valid ? d.draft.trim().toLowerCase() : "#0f6cbd"}
        onChange={(e) => store.setField(["ui", "accent"], e.target.value.toUpperCase())}
      />
    </div>
    <div className={styles.logoSide} role="img" aria-label={t("look.accentSample")}>
      <AccentPreview product={product} accent={valid ? d.draft.trim() : undefined} />
    </div>
    </>
  );
}

const readList = (v: unknown): string[] => (Array.isArray(v) ? v.map(str).filter((x) => x !== "") : []);

/** The languages of the installer: a list to tick, and which one is the default. The first entry of `ui.languages` is the default. */
function LanguagesField() {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const { doc, locale } = useStudio();
  const listed = readList(doc.get(["ui", "languages"]));
  const product = languageOf(doc.get(["product", "language"]));
  const style = str(doc.get(["ui", "style"])) || "modern";
  const known = new Set(LANGUAGES.map((l) => l.culture));
  const def = listed[0] ?? product?.culture ?? "en";
  const extras = listed.slice(1);
  const selected = new Set([def, ...extras]);
  const hasProductLanguage = doc.has(["product", "language"]);
  const unknownListed = [def, ...extras].filter((c) => !known.has(c));

  const write = (next: string[]) => {
    const path: PathSegment[] = ["ui", "languages"];
    store.edit((d) => {
      // English alone, with no product language, is what the installer does without the key.
      if (next.length === 1 && next[0] === "en" && !hasProductLanguage) return d.has(path) ? d.remove(path) : [];
      return d.has(path) ? d.replace(path, next) : d.set(path, next);
    });
  };
  // A new default keeps the old one in the list (untick it to drop it).
  const setDefault = (culture: string) => write([culture, ...(selected.has(def) && def !== culture ? [def] : []), ...extras.filter((x) => x !== culture)]);
  const toggle = (culture: string, on: boolean) => write([def, ...(on ? [...extras.filter((x) => x !== culture), culture] : extras.filter((x) => x !== culture))]);

  return (
    <>
      <p className={styles.note} data-lang-explain="">{t("look.lang.auto")}</p>
      {product && listed[0] !== undefined && product.culture !== listed[0] && <p className={styles.warn} role="status">{t("look.lang.productWins", { language: languageLabel(product, locale) })}</p>}
      <fieldset className={styles.fieldset} data-path="ui.languages">
        <legend className={styles.legend}>
          {t("look.lang.list")} <span className={styles.count}>{t("look.lang.count", { n: selected.size })}</span> <HelpButton path={["ui", "languages"]} helpKey="help.ui.languages" label={t("look.lang.list")} />
        </legend>
        <RadioGroup className={styles.langList} value={def} aria-label={t("look.lang.defaultCol")} onChange={(_, d) => setDefault(d.value)}>
          <div className={styles.langHead} aria-hidden="true">
            <span>{t("look.lang.list")}</span>
            <span className={styles.langCenter}>{t("look.lang.defaultCol")}</span>
          </div>
          {[...LANGUAGES.map((l) => ({ culture: l.culture, label: languageLabel(l, locale) })), ...unknownListed.map((c) => ({ culture: c, label: c }))].map((l) => (
            <div key={l.culture} className={mergeClasses(styles.langRow, selected.has(l.culture) && styles.langRowOn)} data-lang={l.culture}>
              <Checkbox label={l.label} checked={selected.has(l.culture)} disabled={l.culture === def} onChange={(_, d) => toggle(l.culture, d.checked === true)} />
              <span className={styles.langCenter}>
                <Radio value={l.culture} aria-label={t("look.lang.defaultOf", { name: l.label })} />
              </span>
            </div>
          ))}
        </RadioGroup>
      </fieldset>
      <p className={styles.note}>{t("look.lang.defaultKeep")}</p>
      {style === "classic" && extras.length > 0 && <p className={styles.warn} role="status">{t("look.lang.classic")}</p>}
    </>
  );
}

interface TextRow {
  lang: string;
  key: string;
  text: string;
}

function readStrings(raw: unknown): TextRow[] {
  const rows: TextRow[] = [];
  if (raw === null || typeof raw !== "object" || Array.isArray(raw)) return rows;
  for (const [lang, map] of Object.entries(raw as Record<string, unknown>)) {
    if (map === null || typeof map !== "object" || Array.isArray(map)) continue;
    for (const [key, text] of Object.entries(map as Record<string, unknown>)) rows.push({ lang, key, text: str(text) });
  }
  return rows;
}

/** One override: language, text key and the new text. */
function StringRow({ row, siblings }: { row: TextRow; siblings: string[] }) {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const base: PathSegment[] = ["ui", "strings"];
  const keyDraft = useCommitDraft(row.key, (value) => {
    const next = value.trim();
    if (next === "" || next === row.key || siblings.includes(next)) return;
    store.edit((d) => d.renameKey([...base, row.lang, row.key], next));
  });
  const moveTo = (lang: string) => {
    if (lang === row.lang) return;
    store.edit((d) =>
      composeEdits(d.text, [
        (x) => x.remove([...base, row.lang, row.key]),
        (x) => (x.has([...base, lang]) ? x.insertKey([...base, lang], row.key, row.text) : x.has(base) ? x.insertKey(base, lang, { [row.key]: row.text }) : x.set(base, { [lang]: { [row.key]: row.text } })),
      ]),
    );
  };
  const clash = keyDraft.draft.trim() !== row.key && siblings.includes(keyDraft.draft.trim());
  const name = `${row.lang} ${row.key}`;
  return (
    <tr aria-label={name}>
      <td className={styles.td}>
        <Select size="small" aria-label={t("look.str.langOf", { name: row.key })} value={row.lang} onChange={(_, d) => moveTo(d.value)}>
          {LANGUAGES.map((l) => (
            <option key={l.culture} value={l.culture}>
              {l.culture}
            </option>
          ))}
          {!LANGUAGES.some((l) => l.culture === row.lang) && <option value={row.lang}>{row.lang}</option>}
        </Select>
      </td>
      <td className={styles.td}>
        <Input size="small" className={styles.mono} dir="ltr" list="look-text-keys" aria-label={t("look.str.keyOf", { name: row.key })} value={keyDraft.draft} onChange={(_, d) => keyDraft.onChange(d.value)} onBlur={keyDraft.onBlur} aria-invalid={clash ? true : undefined} title={clash ? t("map.nameTaken") : undefined} />
      </td>
      <td className={styles.td}>
        <CellInput path={[...base, row.lang, row.key]} label={t("look.str.textOf", { name: row.key })} placeholder={KNOWN_TEXTS[row.key]} optional={false} />
      </td>
      <td className={styles.td}>
        <IconButton label={t("system.remove", { name })} icon={<Delete16Regular />} onClick={() => store.edit((d) => d.remove([...base, row.lang, row.key]))} />
      </td>
    </tr>
  );
}

/** Replace single installer texts per language, starting from the known texts. */
function StringsEditor() {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const { doc } = useStudio();
  const [query, setQuery] = useState("");
  const rows = readStrings(doc.get(["ui", "strings"]));
  const listed = readList(doc.get(["ui", "languages"]));
  const lang = listed[0] ?? languageOf(doc.get(["product", "language"]))?.culture ?? "en";
  const hits = searchTexts(query);
  const mismatched = rows.filter((r) => KNOWN_TEXTS[r.key] !== undefined && r.text !== "" && placeholdersDiffer(KNOWN_TEXTS[r.key]!, r.text));
  const unknown = rows.filter((r) => KNOWN_TEXTS[r.key] === undefined);

  const add = (key: string) => {
    const base: PathSegment[] = ["ui", "strings"];
    const text = KNOWN_TEXTS[key] ?? "";
    store.edit((d) => (d.has([...base, lang]) ? d.insertKey([...base, lang], key, text) : d.has(base) ? d.insertKey(base, lang, { [key]: text }) : d.set(base, { [lang]: { [key]: text } })));
    setQuery("");
  };
  const firstFree = KNOWN_KEYS.find((k) => k.startsWith("Eui.") && !rows.some((r) => r.lang === lang && r.key === k)) ?? KNOWN_KEYS.find((k) => !rows.some((r) => r.lang === lang && r.key === k)) ?? "";

  return (
    <Section title={t("look.str.section")} description={t("look.str.explain")}>
      <Suggestions id="look-text-keys" values={KNOWN_KEYS} />
      <FieldShell path={["ui", "strings"]} label={t("look.str.search")} helpKey="help.ui.strings">
        <Input value={query} placeholder={t("look.str.searchHint")} onChange={(_, d) => setQuery(d.value)} />
      </FieldShell>
      {query.trim() !== "" && (
        <div aria-live="polite">
          {hits.length === 0 ? (
            <p className={styles.note}>{t("look.str.noHits")}</p>
          ) : (
            <ul className={styles.hits} aria-label={t("look.str.hits")}>
              {hits.map((k) => (
                <li key={k}>
                  <Button appearance="subtle" className={styles.hit} icon={<Add16Regular />} onClick={() => add(k)} aria-label={t("look.str.override", { key: k, lang })}>
                    <span className={styles.mono}>{k}</span>
                    <span className={styles.hitText}>{KNOWN_TEXTS[k]}</span>
                  </Button>
                </li>
              ))}
            </ul>
          )}
        </div>
      )}
      {rows.length === 0 ? (
        <EmptyState text={t("look.str.empty")} action={firstFree ? <Button icon={<Add16Regular />} onClick={() => add(firstFree)}>{t("look.str.add")}</Button> : undefined} />
      ) : (
        <>
          <table className={styles.table} aria-label={t("look.str.section")}>
            <thead>
              <tr>
                <th scope="col" className={mergeClasses(styles.th, styles.colLang)}>{t("look.str.lang")}</th>
                <th scope="col" className={mergeClasses(styles.th, styles.colKey)}>{t("look.str.key")}</th>
                <th scope="col" className={styles.th}>{t("look.str.text")}</th>
                <th scope="col" className={styles.colAct}><span className="sr-only">{t("common.remove")}</span></th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <StringRow key={`${r.lang}.${r.key}`} row={r} siblings={rows.filter((x) => x.lang === r.lang && x.key !== r.key).map((x) => x.key)} />
              ))}
            </tbody>
          </table>
          {unknown.map((r) => <p key={`u.${r.lang}.${r.key}`} className={styles.warn} role="status">{t("look.str.unknown", { key: r.key })}</p>)}
          {mismatched.map((r) => <p key={`m.${r.lang}.${r.key}`} className={styles.warn} role="status">{t("look.str.placeholders", { key: r.key, lang: r.lang })}</p>)}
          {firstFree && <div className={styles.row}><Button icon={<Add16Regular />} onClick={() => add(firstFree)}>{t("look.str.add")}</Button></div>}
        </>
      )}
    </Section>
  );
}

/** Style, logo, accent and the languages of the installer. */
export function LookScreen() {
  const t = useT();
  const store = useStore();
  const styles = useStyles();
  const exes = useInstalledFiles(/\.exe$/i);
  return (
    <Screen title={t("nav.look")} intro={t("page.look.intro")}>
      <Section title={t("look.style")}>
        <StyleField />
      </Section>
      <Section title={t("look.brand")}>
        <LogoField />
        <AccentField />
      </Section>
      <Section title={t("look.finish.section")}>
        <Suggestions id="look-launch" values={exes} />
        <LaunchProgramField label={t("look.launch")} helpKey="help.ui.launchAfterInstall" hint={t("look.launchHint")} ltr list="look-launch" placeholder="MyApp.exe" />
        <p className={styles.note}>{t("look.launch.sync")}</p>
        <div className={styles.row}>
          <Button size="small" appearance="outline" onClick={() => { sessionOf(store).step = "finish"; store.navigatePage("experience"); }}>
            {t("look.launch.openFinish")}
          </Button>
        </div>
      </Section>
      <Section title={t("look.lang.section")}>
        <LanguagesField />
      </Section>
      <Advanced id="look">
        <StringsEditor />
      </Advanced>
    </Screen>
  );
}
