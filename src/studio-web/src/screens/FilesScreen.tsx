import { Button, Input, makeStyles, tokens } from "@fluentui/react-components";
import { Add16Regular, Document16Regular, Folder16Regular, FolderAdd16Regular, Wand16Regular } from "@fluentui/react-icons";
import { useEffect, useRef, useState } from "react";
import { EmptyState } from "../components/EmptyState";
import { ItemList } from "../components/ItemCard";
import { Only, Screen, Section } from "../components/layout";
import { useStore, useStudio, useT } from "../state/context";
import { space, typeScale } from "../theme/tokens";
import { findBuildOutput, normSource, normTarget } from "./autoDetect";
import { PartsEditor } from "./content/PartsEditor";
import { ResultTree } from "./content/ResultTree";
import { addExcludes } from "./content/excludeEdits";
import { RuleCard } from "./content/RuleCard";
import { buildTree, formatSize, mainExecutable } from "./content/tree";
import { useResolved, type ResolvedState } from "./content/useResolved";
import { MergeModulesSection } from "./system/instrumentation";

const useStyles = makeStyles({
  split: { display: "grid", gridTemplateColumns: "minmax(0, 1fr) minmax(0, 1fr)", gap: space.s6, alignItems: "start", "@media (max-width: 900px)": { gridTemplateColumns: "minmax(0, 1fr)" } },
  column: { display: "flex", flexDirection: "column", gap: space.s5, minWidth: 0 },
  toolbar: { display: "flex", gap: space.s2, flexWrap: "wrap", alignItems: "center" },
  hint: { margin: 0, color: tokens.colorNeutralForeground2, ...typeScale.body },
  path: { margin: 0, color: tokens.colorNeutralForeground2, fontFamily: "var(--installo-font-mono, Consolas, monospace)", ...typeScale.caption, overflowWrap: "anywhere" },
  total: { margin: 0, ...typeScale.bodyStrong },
  row: { display: "flex", gap: space.s2, alignItems: "flex-end", flexWrap: "wrap" },
  grow: { flexGrow: 1, minWidth: "160px" },
  sub: { display: "flex", flexDirection: "column", gap: space.s3 },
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

/** What the user gets: the install folder as a tree, built from `installo/resolveFiles`. */
function ResultPane({ root, r }: { root: string; r: ResolvedState }) {
  const s = useStudio();
  const t = useT();
  const styles = useStyles();
  const store = useStore();
  const { files, shortcuts, product } = s.project;
  const entries = r.state === "ok" ? r.entries : [];
  const tree = buildTree(entries);
  const main = mainExecutable(entries, shortcuts.map((x) => x.target), product.name);
  return (
    <Section title={t("files.resultTitle")} description={t("files.resultIntro")}>
      <p className={styles.path} dir="ltr">{root}</p>
      <div aria-live="polite" className={styles.sub}>
        {files.length === 0 && <EmptyState text={t("files.resultEmpty")} />}
        {files.length > 0 && r.state === "unavailable" && <p className={styles.hint}>{t("files.previewUnavailable")}</p>}
        {files.length > 0 && (r.state === "loading" || r.state === "idle") && <p className={styles.hint}>{t("common.loading")}</p>}
        {r.state === "error" && <p className={styles.hint}>{r.message}</p>}
        {r.state === "ok" && (
          <>
            <p className={styles.total}>{t("files.resultTotal", { count: r.total, size: formatSize(tree.size) })}</p>
            {r.entries.length === 0 ? <p className={styles.hint}>{t("files.resultNothing")}</p> : <ResultTree root={tree} main={main} label={t("files.resultTitle")} onLeaveOut={(f) => { const rule = files.find((x) => x.index === f.rule); if (rule && f.rel) addExcludes(store, rule.index, rule.source, [f.rel]); }} />}
            {r.truncated && <p className={styles.hint}>{t("files.resultTruncated")}</p>}
          </>
        )}
      </div>
    </Section>
  );
}

/** Files: the source rules on one side, the result in the install folder on the other. */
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
  const resolved = useResolved(files);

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
    <Screen
      title={t("files.title")}
      intro={t("files.intro")}
      actions={
        <Only keys={["files"]}>
          <Button appearance="primary" icon={<FolderAdd16Regular />} onClick={() => void pick("folder")}>{t("files.chooseFolder")}</Button>
        </Only>
      }
    >
      <Only keys={["files"]}>
        <div className={styles.split}>
          <div className={styles.column}>
            <Section title={t("files.rulesTitle")} description={t("files.how")}>
              <div className={styles.toolbar} role="group" aria-label={t("files.actions")}>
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
                <div className={styles.sub} role="group" aria-label={t("files.subfolderAction")}>
                  <p className={styles.hint}>{t("files.subfolderHint")}</p>
                  <div className={styles.row}>
                    <Input className={styles.grow} value={subSource} dir="ltr" aria-label={t("files.subfolderSource")} placeholder="config/" onChange={(_, d) => setSubSource(d.value)} />
                    <Button onClick={() => void store.client.pickFiles("folder", false).then((r) => r[0] && setSubSource(normSource(r[0], true)))}>{t("files.browse")}</Button>
                    <Input className={styles.grow} value={subName} dir="ltr" aria-label={t("files.subfolderName")} placeholder={t("files.subfolderNamePlaceholder")} onChange={(_, d) => setSubName(d.value)} onKeyDown={(e) => e.key === "Enter" && addSub()} />
                    <Button icon={<Add16Regular />} disabled={normTarget(subName) === "" || subSource.trim() === ""} onClick={addSub}>{t("files.subfolderAdd")}</Button>
                  </div>
                </div>
              )}
              {files.length === 0 ? (
                <EmptyState text={t("files.empty")} />
              ) : (
                <ItemList label={t("files.rulesTitle")} addLabel={t("files.addFolder")} onAdd={() => void pick("folder")} empty="">
                  {files.map((f) => (
                    <RuleCard key={f.index} rule={f} total={files.length} count={resolved.state === "ok" ? resolved.perRule[f.index] : undefined} />
                  ))}
                </ItemList>
              )}
            </Section>
          </div>
          <div className={styles.column}>
            <ResultPane root={root} r={resolved} />
          </div>
        </div>
      </Only>
      <Only keys={["features"]}>
        <PartsEditor />
      </Only>
      <Only keys={["mergeModules"]}>
        <MergeModulesSection />
      </Only>
    </Screen>
  );
}
