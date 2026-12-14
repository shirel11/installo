import { Button, Input, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { Add16Regular, ArrowDown16Regular, ArrowUp16Regular, Delete16Regular, Dismiss12Regular, Document16Regular, Folder16Regular, FolderAdd16Regular, Wand16Regular } from "@fluentui/react-icons";
import { useEffect, useRef, useState } from "react";
import { Advanced, Grid, Screen, Section } from "../components/layout";
import { TextField } from "../components/fields";
import { composeEdits, type TextEdit, type YamlDoc } from "../doc/yamlDoc";
import type { FileRule } from "../doc/model";
import { RpcFailure } from "../host/client";
import { useStore, useStudio, useT } from "../state/context";
import { MergeModulesSection } from "./system/instrumentation";
import { findBuildOutput, isFolderSource, normSource, normTarget, type ResolveResult } from "./autoDetect";

const useStyles = makeStyles({
  hint: { margin: 0, color: tokens.colorNeutralForeground2, fontSize: tokens.fontSizeBase200 },
  how: { margin: 0, padding: tokens.spacingHorizontalM, borderRadius: tokens.borderRadiusMedium, backgroundColor: tokens.colorNeutralBackground3 },
  path: { color: tokens.colorNeutralForeground2, fontFamily: "var(--installo-font-mono, Consolas, monospace)", fontSize: tokens.fontSizeBase200, overflowWrap: "anywhere" },
  toolbar: { display: "flex", gap: tokens.spacingHorizontalS, flexWrap: "wrap", alignItems: "center" },
  mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
  chips: { display: "flex", flexWrap: "wrap", gap: tokens.spacingHorizontalXS, listStyle: "none", margin: 0, padding: 0 },
  chip: { display: "inline-flex", alignItems: "center", gap: tokens.spacingHorizontalXXS, border: `1px solid ${tokens.colorNeutralStroke1}`, borderRadius: tokens.borderRadiusMedium, paddingInlineStart: tokens.spacingHorizontalS },
  preview: { maxHeight: "160px", overflow: "auto", margin: 0, paddingInlineStart: tokens.spacingHorizontalXL, fontFamily: "var(--installo-font-mono, Consolas, monospace)", fontSize: tokens.fontSizeBase200, direction: "ltr", textAlign: "left" },
  row: { display: "flex", gap: tokens.spacingHorizontalS, alignItems: "flex-end", flexWrap: "wrap" },
  summary: { display: "flex", alignItems: "center", gap: tokens.spacingHorizontalS, flexWrap: "wrap", margin: 0 },
  box: { border: `1px dashed ${tokens.colorNeutralStroke1}`, borderRadius: tokens.borderRadiusLarge, padding: tokens.spacingHorizontalM, display: "flex", flexDirection: "column", gap: tokens.spacingVerticalS },
});

const KNOWN_FOLDERS: Record<string, string> = {
  "[ProgramFiles64Folder]": "C:\\Program Files",
  "[ProgramFilesFolder]": "C:\\Program Files (x86)",
  "[ProgramFiles]": "C:\\Program Files",
  "[CommonAppDataFolder]": "C:\\ProgramData",
  "[LocalAppDataFolder]": "%LOCALAPPDATA%",
  "[AppDataFolder]": "%APPDATA%",
  "[FontsFolder]": "C:\\Windows\\Fonts",
};

/** The real path behind an installDir template, with the known folder names resolved. */
export function resolveInstallDir(template: string, manufacturer: string, name: string): string {
  let p = template || "[ProgramFiles]\\[Manufacturer]\\[ProductName]";
  for (const [k, v] of Object.entries(KNOWN_FOLDERS)) p = p.split(k).join(v);
  return p.split("[Manufacturer]").join(manufacturer || "Company").split("[ProductName]").join(name || "Product");
}


/** Turns a shorthand `- publish/` item into `- source: publish/` so keys can be added to it. */
function convertShorthand(index: number, source: string) {
  return (d: YamlDoc): TextEdit[] => (typeof d.get(["files", index]) === "string" ? d.replace(["files", index], { source }) : []);
}

type Preview = { state: "idle" } | { state: "loading" } | { state: "unavailable" } | { state: "error"; message: string } | { state: "ok"; files: string[]; total: number };

/** Live list of the files a rule resolves to, when the host has a language server that can say. */
function usePreview(rule: FileRule | undefined): Preview {
  const store = useStore();
  const [p, setP] = useState<Preview>({ state: "idle" });
  const key = rule ? JSON.stringify([rule.source, rule.exclude]) : "";
  useEffect(() => {
    if (!rule || rule.source === "") return setP({ state: "idle" });
    let cancelled = false;
    setP({ state: "loading" });
    const id = setTimeout(() => {
      const uri = store.getState().uri;
      store.client.rpc<ResolveResult>("installo/resolveFiles", { ...(uri ? { uri } : {}), source: rule.source, exclude: rule.exclude }).then(
        (r) => {
          if (cancelled) return;
          const names = (r?.files ?? []).map((f) => (typeof f === "string" ? (f as string) : f.path));
          setP({ state: "ok", files: names.slice(0, 200), total: typeof r?.total === "number" ? r.total : names.length });
        },
        (e: unknown) => {
          if (cancelled) return;
          setP(e instanceof RpcFailure && e.unavailable ? { state: "unavailable" } : { state: "error", message: e instanceof Error ? e.message : String(e) });
        },
      );
    }, 300);
    return () => {
      cancelled = true;
      clearTimeout(id);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, store]);
  return p;
}

function ExcludeList({ rule }: { rule: FileRule }) {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const [draft, setDraft] = useState("");
  const i = rule.index;
  const add = () => {
    const v = draft.trim();
    if (!v) return;
    setDraft("");
    store.edit((d) =>
      composeEdits(d.text, [
        convertShorthand(i, rule.source),
        (x) => (rule.excludeIsString ? x.set(["files", i, "exclude"], [...rule.exclude, v]) : x.has(["files", i, "exclude"]) ? x.insertItem(["files", i, "exclude"], v) : x.set(["files", i, "exclude"], [v])),
      ]),
    );
  };
  const remove = (n: number) =>
    store.edit((d) => (rule.excludeIsString || rule.exclude.length === 1 ? d.remove(["files", i, "exclude"]) : d.removeItem(["files", i, "exclude"], n)));
  return (
    <div data-path={`files.${i}.exclude`} onFocus={() => store.setActivePath(["files", i, "exclude"])}>
      <strong id={`exclude-label-${i}`}>{t("files.exclude")}</strong>
      <ul className={styles.chips} aria-labelledby={`exclude-label-${i}`}>
        {rule.exclude.map((g, n) => (
          <li key={`${g}-${n}`} className={styles.chip}>
            <span className={mergeClasses("ltr", styles.mono)}>{g}</span>
            <Button size="small" appearance="subtle" icon={<Dismiss12Regular />} aria-label={t("files.removeExclude", { glob: g })} onClick={() => remove(n)} />
          </li>
        ))}
      </ul>
      <div className={styles.row}>
        <Input value={draft} dir="ltr" aria-label={t("files.addExclude")} placeholder="*.pdb" onChange={(_, d) => setDraft(d.value)} onKeyDown={(e) => e.key === "Enter" && add()} />
        <Button icon={<Add16Regular />} onClick={add}>{t("files.addExclude")}</Button>
      </div>
    </div>
  );
}

function RuleEditor({ rule, total, root }: { rule: FileRule; total: number; root: string }) {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const preview = usePreview(rule);
  const i = rule.index;
  const [target, setTarget] = useState(rule.target);
  useEffect(() => setTarget(rule.target), [rule.target]);
  const commitTarget = () => {
    const v = normTarget(target);
    if (v === normTarget(rule.target)) return;
    store.edit((d) =>
      composeEdits(d.text, [convertShorthand(i, rule.source), (x) => (v === "" ? (x.has(["files", i, "target"]) ? x.remove(["files", i, "target"]) : []) : x.set(["files", i, "target"], v))]),
    );
  };
  const sub = normTarget(rule.target);
  const isFolder = isFolderSource(rule.source);
  return (
    <Section title={t("files.ruleTitle", { n: i + 1 })}>
      <p className={styles.summary}>
        {isFolder ? <Folder16Regular aria-hidden="true" /> : <Document16Regular aria-hidden="true" />}
        <span>{t(isFolder ? "files.ruleSummaryFolder" : "files.ruleSummaryFile", { source: rule.source || "?", where: sub ? t("files.inSubfolder", { name: sub }) : t("files.inInstallFolder") })}</span>
      </p>
      {sub && <p className={mergeClasses(styles.path, "ltr")}>{`${root}\\${sub.replace(/\//g, "\\")}`}</p>}
      <div aria-live="polite">
        <strong>{t("files.preview")}</strong>
        {preview.state === "unavailable" && <p className={styles.hint}>{t("files.previewUnavailable")}</p>}
        {preview.state === "loading" && <p className={styles.hint}>{t("common.loading")}</p>}
        {preview.state === "error" && <p className={styles.hint}>{preview.message}</p>}
        {preview.state === "ok" && (
          <>
            <p className={styles.hint}>{t("files.previewCount", { count: preview.total })}</p>
            <ul className={styles.preview}>{preview.files.map((f) => <li key={f}>{f}</li>)}</ul>
          </>
        )}
      </div>
      <ExcludeList rule={rule} />
      <Advanced>
        <Grid>
          <TextField path={rule.shorthand ? ["files", i] : ["files", i, "source"]} label={t("files.source")} helpKey="help.files.source" ltr required />
          <div data-path={`files.${i}.target`} onFocus={() => store.setActivePath(["files", i, "target"])}>
            <label htmlFor={`target-${i}`}><strong>{t("files.target")}</strong></label>
            <Input id={`target-${i}`} value={target} dir="ltr" style={{ width: "100%" }} className={styles.mono} onChange={(_, d) => setTarget(d.value)} onBlur={commitTarget} onKeyDown={(e) => e.key === "Enter" && commitTarget()} />
          </div>
        </Grid>
        {rule.shorthand ? <p className={styles.hint}>{t("files.shorthandNote")}</p> : <TextField path={["files", i, "feature"]} label={t("files.feature")} helpKey="help.files.feature" ltr />}
      </Advanced>
      <div className={styles.toolbar}>
        <Button icon={<ArrowUp16Regular />} disabled={i === 0} onClick={() => store.edit((d) => d.moveItem(["files"], i, i - 1))}>{t("common.moveUp")}</Button>
        <Button icon={<ArrowDown16Regular />} disabled={i >= total - 1} onClick={() => store.edit((d) => d.moveItem(["files"], i, i + 1))}>{t("common.moveDown")}</Button>
        <Button icon={<Delete16Regular />} onClick={() => store.edit((d) => d.removeItem(["files"], i))}>{t("files.removeRule")}</Button>
      </div>
    </Section>
  );
}

/** 7.3 Files: pick the build output folder; everything in it goes into the install folder. Subfolders are an explicit extra. */
export function FilesScreen() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const { files } = s.project;
  const [detect, setDetect] = useState<"idle" | "busy" | "none" | "unavailable">("idle");
  const [subOpen, setSubOpen] = useState(false);
  const [subSource, setSubSource] = useState("");
  const [subName, setSubName] = useState("");
  const root = resolveInstallDir(s.project.installDir, s.project.product.manufacturer, s.project.product.name);

  /** Adds `source` as a rule. A target (subfolder) is written only when the caller passes one explicitly. */
  const addRule = (source: string, target = "") => {
    const tgt = normTarget(target);
    if (files.some((f) => f.source === source && normTarget(f.target) === tgt)) {
      store.notify("info", t("files.ruleExists"));
      return;
    }
    store.edit((d) => d.insertItem(["files"], tgt ? { source, target: tgt } : { source }));
  };

  // The "Add folder" command in the palette picks sources in the store; turn the ones that arrive while this screen is open into rules.
  const seen = useRef(new Set(s.pickedSources));
  useEffect(() => {
    for (const p of s.pickedSources) {
      if (seen.current.has(p)) continue;
      seen.current.add(p);
      addRule(normSource(p, !/\.[A-Za-z0-9]{1,6}$/.test(p)));
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [s.pickedSources]);

  const pick = (kind: "file" | "folder") =>
    store.client.pickFiles(kind, true).then((paths) => {
      for (const p of paths) addRule(normSource(p, kind === "folder"));
    });

  const autoDetect = async () => {
    setDetect("busy");
    const r = await findBuildOutput(store);
    if (r === "unavailable") return setDetect("unavailable");
    if (!r) return setDetect("none");
    setDetect("idle");
    addRule(r.source);
    store.notify("info", t("files.detected", { folder: r.source, count: r.scan.fileCount }));
  };

  const addSub = () => {
    const name = normTarget(subName);
    const src = subSource.trim();
    if (!name || !src) return;
    addRule(normSource(src, /[\\/]$/.test(src)), name);
    setSubSource("");
    setSubName("");
    setSubOpen(false);
  };

  return (
    <Screen title={t("files.title")} intro={t("files.intro")}>
      <p className={styles.how}>{t("files.how")}</p>
      <p className={styles.summary}>
        <Folder16Regular aria-hidden="true" />
        <strong>{t("files.installFolder")}</strong>
        <span className={mergeClasses(styles.path, "ltr")}>{root}</span>
      </p>

      <div className={styles.toolbar} role="group" aria-label={t("files.actions")}>
        <Button appearance="primary" icon={<FolderAdd16Regular />} onClick={() => void pick("folder")}>{t("files.chooseFolder")}</Button>
        {files.length === 0 && detect !== "unavailable" && (
          <Button icon={<Wand16Regular />} disabled={detect === "busy"} onClick={() => void autoDetect()}>{detect === "busy" ? t("files.detecting") : t("files.autoDetect")}</Button>
        )}
        <Button icon={<Document16Regular />} onClick={() => void pick("file")}>{t("files.addFiles")}</Button>
        <Button icon={<Folder16Regular />} aria-expanded={subOpen} onClick={() => setSubOpen((o) => !o)}>{t("files.subfolderAction")}</Button>
      </div>
      <div aria-live="polite">
        {detect === "none" && <p className={styles.hint}>{t("files.detectNone")}</p>}
        {detect === "unavailable" && <p className={styles.hint}>{t("files.detectUnavailable")}</p>}
      </div>

      {subOpen && (
        <div className={styles.box} role="group" aria-label={t("files.subfolderAction")}>
          <p className={styles.hint}>{t("files.subfolderHint")}</p>
          <div className={styles.row}>
            <Input value={subSource} dir="ltr" aria-label={t("files.subfolderSource")} placeholder="config/" onChange={(_, d) => setSubSource(d.value)} />
            <Button onClick={() => void store.client.pickFiles("folder", false).then((r) => r[0] && setSubSource(normSource(r[0], true)))}>{t("files.browse")}</Button>
            <Input value={subName} dir="ltr" aria-label={t("files.subfolderName")} placeholder={t("files.subfolderNamePlaceholder")} onChange={(_, d) => setSubName(d.value)} onKeyDown={(e) => e.key === "Enter" && addSub()} />
            <Button icon={<Add16Regular />} disabled={normTarget(subName) === "" || subSource.trim() === ""} onClick={addSub}>{t("files.subfolderAdd")}</Button>
          </div>
        </div>
      )}

      {files.length === 0 && <p>{t("files.empty")}</p>}
      {files.map((f) => <RuleEditor key={f.index} rule={f} total={files.length} root={root} />)}
      <MergeModulesSection />
    </Screen>
  );
}
