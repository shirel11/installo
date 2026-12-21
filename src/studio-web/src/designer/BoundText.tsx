// A built-in text of the installer window, shown bound to its translation key: the key, the default of every language, the "Modified" mark, the
// placeholders the text may use (with an insert menu) and how the text reads with them replaced. The text itself is the override of the canvas
// language, `ui.strings.<culture>.<key>`; an empty override means the default.
import { Badge, Button, Menu, MenuItem, MenuList, MenuPopover, MenuTrigger, Textarea, makeStyles, tokens } from "@fluentui/react-components";
import { ArrowCounterclockwise16Regular, Braces16Regular, Open16Regular } from "@fluentui/react-icons";
import { useEffect, useRef, useState } from "react";
import { FieldShell } from "../components/fields";
import type { StringKey } from "../i18n";
import { useStudio, useT } from "../state/context";
import { sampleVersion } from "./Canvas";
import { builtInByKey, isolateRuns, previewText, type ReplicaLang } from "./replica";
import { useController } from "./useController";

/** Placeholders a built-in text may use, in the order the pane lists them. */
export const PLACEHOLDERS = ["PRODUCT", "VERSION", "NEXT", "BACK", "CANCEL", "OLD", "CODE"] as const;
export type Placeholder = (typeof PLACEHOLDERS)[number];

/** The placeholders that make sense for a key: the common ones, plus `%OLD%` for the upgrade text and `%CODE%` for the error line. */
export function placeholdersFor(key: string): Placeholder[] {
  return PLACEHOLDERS.filter((p) => (p === "OLD" ? key === "Eui.UpgradeText" : p === "CODE" ? key === "Eui.FailCode" : true));
}

/** The placeholders a text uses, in the order they first appear. */
export function usedPlaceholders(text: string): Placeholder[] {
  const found = new Set<Placeholder>();
  for (const m of text.matchAll(/%([A-Z]+)%/g)) if ((PLACEHOLDERS as readonly string[]).includes(m[1]!)) found.add(m[1] as Placeholder);
  return PLACEHOLDERS.filter((p) => found.has(p));
}

/** The path of the override the pane writes, as shown in the note: `ui.strings.he.Eui.WelcomeTitle`. */
export const overridePath = (culture: string, key: string): string => `ui.strings.${culture}.${key}`;

const useStyles = makeStyles({
  root: { display: "flex", flexDirection: "column", gap: "8px", minWidth: 0 },
  keyRow: { display: "flex", alignItems: "center", flexWrap: "wrap", gap: "6px" },
  chip: {
    fontFamily: "var(--installo-font-mono, Consolas, monospace)",
    fontSize: "12px",
    lineHeight: "16px",
    direction: "ltr",
    unicodeBidi: "isolate",
    paddingBlock: "1px",
    paddingInline: "6px",
    borderRadius: tokens.borderRadiusSmall,
    backgroundColor: tokens.colorNeutralBackground3,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    color: tokens.colorNeutralForeground1,
  },
  defaults: { display: "flex", flexDirection: "column", gap: "2px", margin: 0, padding: 0, listStyle: "none", fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
  defaultLang: { fontWeight: 600 },
  phRow: { display: "grid", gridTemplateColumns: "auto minmax(0, 1fr)", columnGap: "8px", alignItems: "baseline", fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
  used: { fontWeight: 600, color: tokens.colorNeutralForeground1 },
  phList: { display: "flex", flexDirection: "column", gap: "2px", margin: 0, padding: 0, listStyle: "none" },
  preview: {
    padding: "6px 8px",
    borderRadius: tokens.borderRadiusMedium,
    backgroundColor: tokens.colorNeutralBackground3,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    fontSize: "13px",
    lineHeight: "18px",
    overflowWrap: "anywhere",
    textAlign: "start",
  },
  label: { margin: 0, fontSize: "12px", lineHeight: "16px", fontWeight: 600, color: tokens.colorNeutralForeground2 },
  note: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
  row: { display: "flex", gap: "8px", flexWrap: "wrap", alignItems: "center" },
  mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)", direction: "ltr", unicodeBidi: "isolate" },
});

/** One built-in text, bound to `Eui.<name>`. `label` names it for the person (the box label). */
export function BoundText({ keyName, label, compact, children }: { keyName: string; label: string; /** Leaves out the placeholder list (a part with several texts). */ compact?: boolean; /** Extra content under the key row (the pane of a title says that the screen has a text of its own). */ children?: React.ReactNode }) {
  const ctl = useController();
  const t = useT();
  const styles = useStyles();
  const { project } = useStudio();
  const lang: ReplicaLang = ctl.lang;
  const value = ctl.overrides[keyName] ?? "";
  const modified = value !== "" && value !== ctl.builtInString(keyName);
  const [draft, setDraft] = useState(value);
  const box = useRef<HTMLTextAreaElement>(null);
  useEffect(() => setDraft(value), [value]);
  const commit = () => {
    if (draft !== value) ctl.setOverride(keyName, draft.trim());
  };
  const effective = draft !== "" ? draft : ctl.builtInString(keyName);
  const p = project.product;
  const resolved = previewText(effective, ctl.model, lang, { name: p.name || t("designer.sampleProduct"), version: sampleVersion(p.version), manufacturer: p.manufacturer || undefined });
  const defaults = { en: builtInByKey("en")[keyName] ?? "", he: builtInByKey("he")[keyName] ?? "" };
  const allowed = placeholdersFor(keyName);
  const used = usedPlaceholders(builtInByKey("en")[keyName] ?? "");
  const insert = (ph: Placeholder) => {
    const el = box.current;
    const token = `%${ph}%`;
    const at = el ? [el.selectionStart ?? draft.length, el.selectionEnd ?? draft.length] : [draft.length, draft.length];
    // An empty box starts from the default text, so a placeholder is added to what the installer shows now.
    const base = draft !== "" ? draft : ctl.builtInString(keyName);
    const from = draft !== "" ? at[0]! : base.length;
    const to = draft !== "" ? at[1]! : base.length;
    const next = base.slice(0, from) + token + base.slice(to);
    setDraft(next);
    ctl.setOverride(keyName, next.trim());
    window.setTimeout(() => {
      box.current?.focus();
      const pos = from + token.length;
      box.current?.setSelectionRange(pos, pos);
    }, 0);
  };
  const path = overridePath(ctl.culture, keyName);

  return (
    <div className={styles.root} data-bound-key={keyName}>
      <div className={styles.keyRow}>
        <span className={styles.label}>{t("designer.bound.key")}</span>
        <code className={styles.chip} data-bound-chip="">
          {keyName}
        </code>
        <Badge appearance="tint" color={modified ? "warning" : "informative"} size="small" data-bound-state={modified ? "modified" : "default"}>
          {modified ? t("designer.bound.modified") : t("designer.bound.builtinBadge")}
        </Badge>
      </div>
      {children}
      <FieldShell path={["ui", "strings", ctl.culture, keyName]} label={label} helpKey="help.ui.strings">
        <Textarea
          ref={box}
          rows={2}
          resize="vertical"
          value={draft}
          placeholder={isolateRuns(ctl.builtInString(keyName))}
          dir={lang === "he" ? "rtl" : "ltr"}
          aria-label={label}
          onChange={(_, d) => setDraft(d.value)}
          onBlur={commit}
          onKeyDown={(e) => {
            if (e.key === "Enter" && !e.shiftKey) {
              e.preventDefault();
              commit();
            }
          }}
        />
      </FieldShell>
      <div className={styles.row}>
        <Menu>
          <MenuTrigger disableButtonEnhancement>
            <Button size="small" appearance="outline" icon={<Braces16Regular />}>
              {t("designer.bound.insert")}
            </Button>
          </MenuTrigger>
          <MenuPopover>
            <MenuList>
              {allowed.map((ph) => (
                <MenuItem key={ph} onClick={() => insert(ph)}>
                  <span className={styles.mono}>{`%${ph}%`}</span> {t(`designer.bound.ph.${ph}` as StringKey)}
                </MenuItem>
              ))}
            </MenuList>
          </MenuPopover>
        </Menu>
        <Button size="small" appearance="outline" icon={<ArrowCounterclockwise16Regular />} disabledFocusable={!modified} onClick={() => ctl.setOverride(keyName, "")}>
          {t("designer.bound.reset")}
        </Button>
        <Button size="small" appearance="outline" icon={<Open16Regular />} onClick={() => ctl.openTranslations(keyName)}>
          {t("designer.bound.open")}
        </Button>
      </div>
      <p className={styles.label}>{t("designer.bound.preview")}</p>
      <div className={styles.preview} dir={lang === "he" ? "rtl" : "ltr"} data-bound-preview="">
        {resolved}
      </div>
      <p className={styles.label}>{t("designer.bound.defaultIn", { lang: t("designer.key.lang.en") })}</p>
      <ul className={styles.defaults}>
        <li dir="ltr" lang="en" data-bound-default="en">
          {defaults.en}
        </li>
      </ul>
      <p className={styles.label}>{t("designer.bound.defaultIn", { lang: t("designer.key.lang.he") })}</p>
      <ul className={styles.defaults}>
        <li dir="rtl" lang="he" data-bound-default="he">
          {isolateRuns(defaults.he)}
        </li>
      </ul>
      {!compact && <p className={styles.label}>{t("designer.bound.placeholders")}</p>}
      {!compact && <ul className={styles.phList}>
        {allowed.map((ph) => (
          <li key={ph} className={styles.phRow}>
            <span className={`${styles.mono} ${used.includes(ph) ? styles.used : ""}`}>{`%${ph}%`}</span>
            <span>
              {t(`designer.bound.ph.${ph}` as StringKey)}
              {used.includes(ph) ? ` (${t("designer.bound.usedHere")})` : ""}
            </span>
          </li>
        ))}
      </ul>}
      <p className={styles.note} data-bound-note="">
        {t("designer.bound.note", { lang: t(`designer.key.lang.${lang}`), path: `\u2066${path}\u2069` })}
      </p>
    </div>
  );
}
