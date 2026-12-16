import { Button, Input, Switch, Tooltip, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { Add16Regular, ArrowDownload16Regular, ArrowUndo16Regular, ArrowUpload16Regular, ChevronDown16Regular, ChevronRight16Regular, Search16Regular } from "@fluentui/react-icons";
import { Fragment, useEffect, useMemo, useRef, useState } from "react";
import { EmptyState } from "../../components/EmptyState";
import { DeleteNamed } from "../../components/DeleteNamed";
import { Screen } from "../../components/layout";
import { composeEdits } from "../../doc/yamlDoc";
import { useStore, useStudio, useT } from "../../state/context";
import { KEY_PATTERN, countRefs } from "../../state/refEdits";
import { space, typeScale } from "../../theme/tokens";
import { languageLabel, languageOf } from "../look/languages";
import { useCommitDraft } from "../system/parts";
import { NameBox } from "../values/NameBox";
import {
  addKeyEdits,
  builtInMatches,
  defaultText,
  effectiveText,
  isModified,
  isRtlCulture,
  numberedKey,
  readBuiltIn,
  readCsv,
  readTexts,
  resetBuiltInEdits,
  rowMatches,
  setBuiltInEdits,
  setCellEdits,
  splitBuiltInCells,
  toCsv,
  type BuiltInCatalog,
  type BuiltInRow,
  type TextRow,
} from "./textsModel";

const useStyles = makeStyles({
  toolbar: { display: "flex", gap: space.s3, alignItems: "center", flexWrap: "wrap" },
  grow: { flexGrow: 1, minWidth: "180px", maxWidth: "320px" },
  scroll: { overflowX: "auto", maxWidth: "100%" },
  table: { borderCollapse: "collapse", width: "100%", minWidth: "560px", tableLayout: "fixed" },
  th: { textAlign: "start", paddingBlock: space.s2, paddingInline: space.s2, color: tokens.colorNeutralForeground2, ...typeScale.caption, fontWeight: 600, borderBlockEndWidth: "1px", borderBlockEndStyle: "solid", borderBlockEndColor: tokens.colorNeutralStroke1, verticalAlign: "bottom" },
  keyCol: { width: "26%" },
  actCol: { width: "44px" },
  td: { paddingBlock: space.s2, paddingInline: space.s2, verticalAlign: "top", borderBlockEndWidth: "1px", borderBlockEndStyle: "solid", borderBlockEndColor: tokens.colorNeutralStroke2 },
  code: { fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
  sub: { margin: 0, color: tokens.colorNeutralForeground3, ...typeScale.caption },
  missing: { boxShadow: `inset 0 0 0 1px ${tokens.colorPaletteMarigoldBorder2}`, borderRadius: tokens.borderRadiusMedium },
  cellInput: { width: "100%", "& input::placeholder": { fontStyle: "italic" } },
  note: { margin: 0, color: tokens.colorNeutralForeground2, ...typeScale.body },
  hidden: { display: "none" },
  lang: { display: "flex", flexDirection: "column", gap: "1px" },
  code2: { color: tokens.colorNeutralForeground3, fontWeight: 400 },
  section: { display: "flex", flexDirection: "column", gap: space.s2, marginBlockStart: space.s4 },
  sectionHead: { justifyContent: "flex-start", fontWeight: 600 },
  groupRow: { backgroundColor: tokens.colorNeutralBackground2 },
  groupBtn: { justifyContent: "flex-start", fontWeight: 600, width: "100%" },
  modified: { boxShadow: `inset 0 0 0 1px ${tokens.colorBrandStroke1}`, borderRadius: tokens.borderRadiusMedium },
  flash: { backgroundColor: tokens.colorBrandBackground2, boxShadow: `inset 0 0 0 2px ${tokens.colorBrandStroke1}` },
  cellRow: { display: "flex", alignItems: "center", gap: space.s1 },
  mark: { color: tokens.colorBrandForeground1, ...typeScale.caption },
});

/** Identifies the input of one key in one language, so a navigation can find and focus it. */
const cellId = (key: string, culture: string): string => `${key}|${culture}`;

/** One editable built-in text: shows the shipped text until the project overrides it; a modified cell can go back to the shipped text. */
function BuiltInCell({ row, culture, languages, flash }: { row: BuiltInRow; culture: string; languages: string[]; flash?: boolean }) {
  const store = useStore();
  const t = useT();
  const { locale } = useStudio();
  const styles = useStyles();
  const external = effectiveText(row, culture);
  const modified = isModified(row, culture);
  const d = useCommitDraft(external, (v) => store.edit((doc) => setBuiltInEdits(doc, row, culture, v)));
  const lang = languageOf(culture);
  const name = `${row.key}: ${lang ? languageLabel(lang, locale) : culture}`;
  return (
    <div className={styles.cellRow}>
      <Input
        className={mergeClasses(styles.cellInput, modified && styles.modified, flash && styles.flash)}
        dir={isRtlCulture(culture) ? "rtl" : "ltr"}
        lang={culture}
        data-cell={cellId(row.key, culture)}
        value={d.draft}
        aria-label={name}
        aria-description={modified ? t("texts.builtIn.modifiedCell") : undefined}
        onChange={(_, data) => d.onChange(data.value)}
        onBlur={d.onBlur}
        onKeyDown={(e) => e.key === "Enter" && d.onBlur()}
      />
      {modified && (
        <Tooltip content={t("texts.builtIn.reset", { text: defaultText(row, culture) })} relationship="label">
          <Button
            size="small"
            appearance="subtle"
            icon={<ArrowUndo16Regular />}
            aria-label={`${t("texts.builtIn.resetCell")}: ${name}`}
            onClick={() => store.edit((doc) => resetBuiltInEdits(doc, row.key, culture))}
          />
        </Tooltip>
      )}
    </div>
  );
}

/** One editable cell: the text of one key in one language, written in the direction of that language. */
function Cell({ row, culture, languages, placeholder, flash }: { row: TextRow; culture: string; languages: string[]; placeholder?: string; flash?: boolean }) {
  const store = useStore();
  const t = useT();
  const { locale } = useStudio();
  const styles = useStyles();
  const external = row.values[culture] ?? "";
  const rtl = isRtlCulture(culture);
  const d = useCommitDraft(external, (v) => store.edit((doc) => setCellEdits(doc, row.key, culture, v, languages)));
  const lang = languageOf(culture);
  const gap = row.missing.includes(culture);
  return (
    <Input
      className={mergeClasses(styles.cellInput, gap && styles.missing, flash && styles.flash)}
      dir={rtl ? "rtl" : "ltr"}
      lang={culture}
      data-cell={cellId(row.key, culture)}
      value={d.draft}
      placeholder={placeholder}
      aria-label={`${row.key}: ${lang ? languageLabel(lang, locale) : culture}`}
      aria-description={gap ? t("texts.missingCell") : undefined}
      onChange={(_, data) => d.onChange(data.value)}
      onBlur={d.onBlur}
      onKeyDown={(e) => e.key === "Enter" && d.onBlur()}
    />
  );
}

/** The page "Translations": a text key per row, a column per language of the project. */
export function TextsScreen() {
  const t = useT();
  const store = useStore();
  const styles = useStyles();
  const s = useStudio();
  const { doc } = s;
  const [query, setQuery] = useState("");
  const [onlyMissing, setOnlyMissing] = useState(false);
  const [catalog, setCatalog] = useState<BuiltInCatalog | undefined>(undefined);
  const [builtInOpen, setBuiltInOpen] = useState(false);
  const [openGroups, setOpenGroups] = useState<ReadonlySet<string>>(new Set());
  const fileInput = useRef<HTMLInputElement>(null);
  const [target, setTarget] = useState<{ id: string } | undefined>(undefined);
  const [flash, setFlash] = useState<string | undefined>(undefined);
  const appliedFocus = useRef(-1);

  const listed = useMemo(() => {
    const v = doc.get(["ui", "languages"]);
    return Array.isArray(v) ? v.filter((x): x is string => typeof x === "string" && x !== "") : [];
  }, [doc]);
  const product = languageOf(doc.get(["product", "language"]));
  const languages = listed.length > 0 ? listed : [product?.culture ?? "en"];
  const rows = useMemo(() => readTexts(doc.get(["texts"]), languages), [doc, languages.join("|")]); // eslint-disable-line react-hooks/exhaustive-deps
  // The shipped texts of the built-in screens, per language of the project. Without a language server there are none to show.
  const languagesKey = languages.join("|");
  useEffect(() => {
    let live = true;
    store.client.rpc<BuiltInCatalog>("installo/builtinTexts", { languages }).then(
      (r) => live && setCatalog(r),
      () => live && setCatalog(undefined),
    );
    return () => {
      live = false;
    };
  }, [store, languagesKey]); // eslint-disable-line react-hooks/exhaustive-deps
  const builtIn = useMemo(() => readBuiltIn(catalog, doc.get(["ui", "strings"]), languages), [catalog, doc, languagesKey]); // eslint-disable-line react-hooks/exhaustive-deps
  const searching = query.trim() !== "";
  const builtInShown = onlyMissing ? [] : builtIn.map((g) => ({ ...g, rows: g.rows.filter((r) => builtInMatches(r, query, languages)) })).filter((g) => g.rows.length > 0);
  const builtInTotal = builtIn.reduce((n, g) => n + g.rows.length, 0);
  const builtInModified = builtIn.reduce((n, g) => n + g.rows.filter((r) => languages.some((l) => isModified(r, l))).length, 0);
  // A navigation from the designer ("Go to field") opens the row: built-in texts through ["ui","strings",culture,key], user texts through ["texts",key,...].
  // The focus token is applied once; it waits until the catalog has loaded when it points at a built-in text.
  const focusPath = s.focusPath;
  useEffect(() => {
    if (!focusPath || appliedFocus.current === s.focusToken) return;
    if (focusPath[0] === "ui" && focusPath[1] === "strings" && typeof focusPath[2] === "string" && typeof focusPath[3] === "string") {
      if (builtIn.length === 0) return; // the shipped texts are still loading
      appliedFocus.current = s.focusToken;
      const culture = focusPath[2];
      const key = focusPath[3];
      const group = builtIn.find((g) => g.rows.some((r) => r.key === key));
      if (!group) return;
      setQuery("");
      setOnlyMissing(false);
      setBuiltInOpen(true);
      setOpenGroups((now) => new Set(now).add(group.id));
      setTarget({ id: cellId(key, culture) });
    } else if (focusPath[0] === "texts" && typeof focusPath[1] === "string") {
      appliedFocus.current = s.focusToken;
      const key = focusPath[1];
      const culture = typeof focusPath[2] === "string" && languages.includes(focusPath[2]) ? focusPath[2] : def;
      if (!rows.some((r) => r.key === key)) return;
      setQuery("");
      setOnlyMissing(false);
      setTarget({ id: cellId(key, culture) });
    } else {
      appliedFocus.current = s.focusToken;
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [s.focusToken, focusPath, builtIn, rows]);
  // Once the row is rendered, scroll to its cell, focus it and flash it briefly.
  useEffect(() => {
    if (!target) return;
    const el = [...document.querySelectorAll<HTMLInputElement>("input[data-cell]")].find((x) => x.dataset.cell === target.id);
    if (!el) return;
    el.focus();
    el.scrollIntoView?.({ block: "center" });
    setFlash(target.id);
    const timer = setTimeout(() => setFlash(undefined), 1500);
    return () => clearTimeout(timer);
  }, [target]);

  const toggleGroup = (id: string) => setOpenGroups((now) => { const next = new Set(now); if (!next.delete(id)) next.add(id); return next; });
  const shown = rows.filter((r) => rowMatches(r, query) && (!onlyMissing || r.missing.length > 0));
  const missingTotal = rows.filter((r) => r.missing.length > 0).length;
  const def = languages[0]!;

  const [fresh, setFresh] = useState<string | undefined>(undefined);
  const add = () =>
    store.edit((d) => {
      const now = d.get(["texts"]);
      const key = numberedKey("text", now && typeof now === "object" ? Object.keys(now) : []);
      setFresh(key);
      return addKeyEdits(d, key);
    });
  // A new key puts the caret in its name, so the user can type the real name at once.
  useEffect(() => {
    if (!fresh || !rows.some((r) => r.key === fresh)) return;
    const box = [...document.querySelectorAll<HTMLInputElement>("input[aria-label]")].find((el) => el.getAttribute("aria-label") === `${t("texts.key")}: ${fresh}`);
    if (box) {
      box.focus();
      box.select();
      setFresh(undefined);
    }
  }, [fresh, rows, t]);

  const exportCsv = () => {
    const csv = toCsv(rows, languages, builtIn);
    try {
      const url = URL.createObjectURL(new Blob([csv], { type: "text/csv;charset=utf-8" }));
      const a = document.createElement("a");
      a.href = url;
      a.download = "texts.csv";
      a.click();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch {
      void navigator.clipboard?.writeText(csv);
    }
    store.notify("info", t("texts.exported", { count: rows.length }) + (builtInTotal > 0 ? " " + t("texts.exportedBuiltIn", { count: builtInTotal }) : ""));
  };

  const importCsv = async (file: File) => {
    const content = typeof file.text === "function" ? await file.text() : await new Promise<string>((ok) => { const r = new FileReader(); r.onload = () => ok(String(r.result)); r.readAsText(file); });
    const parsed = readCsv(content, languages);
    const split = splitBuiltInCells(parsed.cells, builtIn);
    const valid = split.texts.filter((c) => KEY_PATTERN.test(c.key));
    const keys = new Set(valid.map((c) => c.key));
    store.edit((d) =>
      composeEdits(d.text, [
        ...[...keys].map((k) => (x: typeof d) => (x.has(["texts", k]) ? [] : addKeyEdits(x, k))),
        ...valid.map((c) => (x: typeof d) => setCellEdits(x, c.key, c.culture, c.value, languages)),
        ...split.builtIn.map((c) => (x: typeof d) => setBuiltInEdits(x, c.row, c.culture, c.value)),
      ]),
    );
    const changed = new Set(split.builtIn.filter((c) => effectiveText(c.row, c.culture) !== c.value).map((c) => c.row.key)).size;
    store.notify("info", t("texts.imported", { count: keys.size }) + (changed > 0 ? " " + t("texts.importedBuiltIn", { count: changed }) : "") + (parsed.ignored.length > 0 ? " " + t("texts.importIgnored", { columns: parsed.ignored.join(", ") }) : ""));
  };

  return (
    <Screen
      title={t("nav.texts")}
      intro={t("page.texts.intro")}
      actions={
        <Button appearance="primary" icon={<Add16Regular />} onClick={add}>
          {t("texts.add")}
        </Button>
      }
    >
      {languages.length === 1 && (
        <p className={styles.note}>
          {t("texts.oneLanguage")}{" "}
          <Button appearance="transparent" size="small" onClick={() => store.navigatePage("look")}>
            {t("texts.openLook")}
          </Button>
        </p>
      )}
      <div className={styles.toolbar} role="group" aria-label={t("texts.tools")}>
        <Input
          className={styles.grow}
          size="small"
          value={query}
          contentBefore={<Search16Regular />}
          placeholder={t("texts.search")}
          aria-label={t("texts.search")}
          onChange={(_, d) => setQuery(d.value)}
        />
        <Tooltip content={t("texts.onlyMissingRule")} relationship="description">
          <Switch checked={onlyMissing} label={t("texts.onlyMissing", { count: missingTotal })} onChange={(_, d) => setOnlyMissing(d.checked)} />
        </Tooltip>
        <Button size="small" icon={<ArrowDownload16Regular />} disabled={rows.length === 0 && builtInTotal === 0} onClick={exportCsv}>
          {t("texts.export")}
        </Button>
        <Button size="small" icon={<ArrowUpload16Regular />} onClick={() => fileInput.current?.click()}>
          {t("texts.import")}
        </Button>
        <input
          ref={fileInput}
          className={styles.hidden}
          type="file"
          accept=".csv,text/csv"
          aria-label={t("texts.importFile")}
          tabIndex={-1}
          onChange={(e) => {
            const f = e.target.files?.[0];
            e.target.value = "";
            if (f) void importCsv(f);
          }}
        />
      </div>
      {rows.length === 0 ? (
        <EmptyState text={t("texts.empty")} />
      ) : shown.length === 0 && builtInShown.length === 0 ? (
        <p className={styles.note}>{t("texts.noMatch")}</p>
      ) : shown.length === 0 ? null : (
        <div className={styles.scroll}>
          <table className={styles.table} aria-label={t("nav.texts")}>
            <thead>
              <tr>
                <th scope="col" className={mergeClasses(styles.th, styles.keyCol)}>
                  {t("texts.key")}
                </th>
                {languages.map((l) => {
                  const lang = languageOf(l);
                  return (
                    <th key={l} scope="col" className={styles.th} lang={l}>
                      <span className={styles.lang}>
                        <span>{lang ? languageLabel(lang, s.locale) : l}</span>
                        <span className={styles.code2}>
                          {l}
                          {l === def ? ` - ${t("texts.default")}` : ""}
                        </span>
                      </span>
                    </th>
                  );
                })}
                <th scope="col" className={mergeClasses(styles.th, styles.actCol)}>
                  <span className="sr-only">{t("texts.actions")}</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {shown.map((row) => {
                const used = countRefs(s.text, "texts", row.key);
                return (
                  <tr key={row.key}>
                    <td className={mergeClasses(styles.td, styles.keyCol)}>
                      <NameBox section="texts" name={row.key} siblings={rows.filter((r) => r.key !== row.key).map((r) => r.key)} label={`${t("texts.key")}: ${row.key}`} />
                      <p className={styles.sub}>{used === 0 ? t("vals.used.none") : used === 1 ? t("vals.used.one") : t("vals.used.many", { count: used })}</p>
                    </td>
                    {languages.map((l) => (
                      <td key={l} className={styles.td}>
                        <Cell row={row} culture={l} languages={languages} flash={flash === cellId(row.key, l)} placeholder={row.plain && l !== def ? t("texts.sameEverywhere") : l !== def ? (row.values[def] ?? undefined) : undefined} />
                      </td>
                    ))}
                    <td className={styles.td}>
                      <DeleteNamed section="texts" name={row.key} uses={used} label={t("texts.delete", { key: row.key })} />
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}
      {builtIn.length > 0 && !onlyMissing && (searching ? builtInShown.length > 0 : true) && (
        <section className={styles.section} aria-label={t("texts.builtIn.title")}>
          <Button
            appearance="subtle"
            className={styles.sectionHead}
            icon={builtInOpen || searching ? <ChevronDown16Regular /> : <ChevronRight16Regular />}
            aria-expanded={builtInOpen || searching}
            onClick={() => setBuiltInOpen(!builtInOpen)}
          >
            {t("texts.builtIn.title")} ({builtInTotal}
            {builtInModified > 0 ? `, ${t("texts.builtIn.modifiedCount", { count: builtInModified })}` : ""})
          </Button>
          {(builtInOpen || searching) && (
            <>
              <p className={styles.note}>{t("texts.builtIn.intro")}</p>
              {builtInShown.length === 0 ? (
                <p className={styles.note}>{t("texts.noMatch")}</p>
              ) : (
                <div className={styles.scroll}>
                  <table className={styles.table} aria-label={t("texts.builtIn.title")}>
                    <thead>
                      <tr>
                        <th scope="col" className={mergeClasses(styles.th, styles.keyCol)}>
                          {t("texts.key")}
                        </th>
                        {languages.map((l) => {
                          const lang = languageOf(l);
                          return (
                            <th key={l} scope="col" className={styles.th} lang={l}>
                              {lang ? languageLabel(lang, s.locale) : l}
                            </th>
                          );
                        })}
                      </tr>
                    </thead>
                    <tbody>
                      {builtInShown.map((g) => {
                        const open = searching || openGroups.has(g.id);
                        const modifiedHere = g.rows.filter((r) => languages.some((l) => isModified(r, l))).length;
                        return (
                          <Fragment key={g.id}>
                            <tr className={styles.groupRow}>
                              <td className={styles.td} colSpan={languages.length + 1}>
                                <Button
                                  appearance="transparent"
                                  size="small"
                                  className={styles.groupBtn}
                                  icon={open ? <ChevronDown16Regular /> : <ChevronRight16Regular />}
                                  aria-expanded={open}
                                  onClick={() => toggleGroup(g.id)}
                                >
                                  {t(`texts.group.${g.id}` as never)} ({g.rows.length}
                                  {modifiedHere > 0 ? `, ${t("texts.builtIn.modifiedCount", { count: modifiedHere })}` : ""})
                                </Button>
                              </td>
                            </tr>
                            {open &&
                              g.rows.map((row) => (
                                <tr key={row.key}>
                                  <td className={mergeClasses(styles.td, styles.keyCol)}>
                                    <span className={styles.code}>
                                      <bdi>{row.key}</bdi>
                                    </span>
                                    {languages.some((l) => isModified(row, l)) && <p className={styles.mark}>{t("texts.builtIn.modified")}</p>}
                                  </td>
                                  {languages.map((l) => (
                                    <td key={l} className={styles.td}>
                                      <BuiltInCell row={row} culture={l} languages={languages} flash={flash === cellId(row.key, l)} />
                                    </td>
                                  ))}
                                </tr>
                              ))}
                          </Fragment>
                        );
                      })}
                    </tbody>
                  </table>
                </div>
              )}
            </>
          )}
        </section>
      )}
    </Screen>
  );
}
