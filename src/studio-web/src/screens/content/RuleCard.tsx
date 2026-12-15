import { Button, Input, makeStyles, tokens } from "@fluentui/react-components";
import { Add16Regular, Checkmark16Regular, Delete16Regular, Dismiss12Regular, Document16Regular, Folder16Regular } from "@fluentui/react-icons";
import { useState } from "react";
import { TextField } from "../../components/fields";
import { ItemCard, moveActions } from "../../components/ItemCard";
import { Advanced } from "../../components/layout";
import type { FileRule } from "../../doc/model";
import { composeEdits } from "../../doc/yamlDoc";
import { useStore, useT } from "../../state/context";
import { space, typeScale } from "../../theme/tokens";
import { isFolderSource, normTarget } from "../autoDetect";
import { CommitField } from "./CommitField";
import { ExcludePicker } from "./ExcludePicker";
import { addExcludes, convertShorthand, removeExclude } from "./excludeEdits";
import { FeatureSelect } from "./FeatureSelect";

const useStyles = makeStyles({
  chips: { display: "flex", flexWrap: "wrap", gap: space.s1, listStyle: "none", margin: 0, padding: 0 },
  chip: { display: "inline-flex", alignItems: "center", border: `1px solid ${tokens.colorNeutralStroke1}`, borderRadius: tokens.borderRadiusMedium, paddingInlineStart: space.s2, ...typeScale.caption },
  mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
  row: { display: "flex", gap: space.s2, alignItems: "center", flexWrap: "wrap" },
  grow: { flexGrow: 1, minWidth: "160px", maxWidth: "320px" },
  label: { ...typeScale.bodyStrong },
  hint: { margin: 0, color: tokens.colorNeutralForeground2, ...typeScale.caption },
});

export { convertShorthand };

function Excludes({ rule }: { rule: FileRule }) {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const [draft, setDraft] = useState("");
  const i = rule.index;
  const [open, setOpen] = useState(false);
  const add = () => {
    const v = draft.trim();
    if (!v) return;
    setDraft("");
    addExcludes(store, i, rule.source, [v]);
  };
  const pickable = rule.source !== "" && (isFolderSource(rule.source) || /[*?]/.test(rule.source));
  return (
    <div data-path={`files.${i}.exclude`} onFocus={() => store.setActivePath(["files", i, "exclude"])}>
      <span id={`exclude-label-${i}`} className={styles.label}>{t("files.exclude")}</span>
      {rule.exclude.length > 0 && (
        <ul className={styles.chips} aria-labelledby={`exclude-label-${i}`}>
          {rule.exclude.map((g, n) => (
            <li key={`${g}-${n}`} className={styles.chip}>
              <span className={`ltr ${styles.mono}`}>{g}</span>
              <Button size="small" appearance="subtle" icon={<Dismiss12Regular />} aria-label={t("files.removeExclude", { glob: g })} onClick={() => removeExclude(store, i, g)} />
            </li>
          ))}
        </ul>
      )}
      <div className={styles.row}>
        <Input className={styles.grow} value={draft} dir="ltr" aria-label={t("files.addExclude")} placeholder="*.pdb" onChange={(_, d) => setDraft(d.value)} onKeyDown={(e) => e.key === "Enter" && add()} />
        <Button icon={<Add16Regular />} onClick={add}>{t("files.addExclude")}</Button>
        {pickable && (
          <Button icon={<Checkmark16Regular />} aria-expanded={open} onClick={() => setOpen((o) => !o)}>
            {open ? t("pick.exclude.close") : t("pick.exclude.open")}
          </Button>
        )}
      </div>
      {open && pickable && <ExcludePicker rule={rule} />}
    </div>
  );
}

/** One source rule: what to take, where it goes, what to leave out, which optional part owns it. */
export function RuleCard({ rule, total, count }: { rule: FileRule; total: number; count: number | undefined }) {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const i = rule.index;
  const sub = normTarget(rule.target);
  const folder = isFolderSource(rule.source);
  const where = sub ? t("files.inSubfolder", { name: sub }) : t("files.inInstallFolder");
  const commitTarget = (value: string) => {
    const v = normTarget(value);
    if (v === sub) return;
    store.edit((d) => composeEdits(d.text, [convertShorthand(i, rule.source), (x) => (v === "" ? (x.has(["files", i, "target"]) ? x.remove(["files", i, "target"]) : []) : x.set(["files", i, "target"], v))]));
  };
  const name = rule.source || t("files.ruleTitle", { n: i + 1 });
  return (
    <ItemCard
      title={name}
      ltrTitle
      summary={`${count !== undefined ? t("files.previewCount", { count }) + " - " : ""}${where}`}
      collapsible={false}
      actions={[
        ...moveActions(i, total, (from, to) => store.edit((d) => d.moveItem(["files"], from, to)), t, name),
        { id: "remove", label: t("files.removeRule"), icon: <Delete16Regular />, onClick: () => store.edit((d) => d.removeItem(["files"], i)) },
      ]}
    >
      <p className={styles.hint}>
        {folder ? <Folder16Regular aria-hidden="true" /> : <Document16Regular aria-hidden="true" />} {t(folder ? "files.ruleSummaryFolder" : "files.ruleSummaryFile", { source: rule.source || "?", where })}
      </p>
      <Excludes rule={rule} />
      {rule.shorthand ? null : <FeatureSelect path={["files", i, "feature"]} />}
      <Advanced>
        <TextField path={rule.shorthand ? ["files", i] : ["files", i, "source"]} label={t("files.source")} helpKey="help.files.source" ltr required />
        <CommitField path={["files", i, "target"]} label={t("files.target")} helpKey="help.files.target" ltr value={rule.target} onCommit={commitTarget} placeholder="config" />
        {rule.shorthand && <p className={styles.hint}>{t("files.shorthandNote")}</p>}
      </Advanced>
    </ItemCard>
  );
}

