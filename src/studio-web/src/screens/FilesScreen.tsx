import { Button, Input, Menu, MenuItem, MenuList, MenuPopover, MenuTrigger, Tree, TreeItem, TreeItemLayout, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { Add16Regular, ArrowDown16Regular, ArrowUp16Regular, Delete16Regular, Document16Regular, Dismiss12Regular, Folder16Regular, FolderAdd16Regular } from "@fluentui/react-icons";
import { useEffect, useMemo, useState } from "react";
import { Advanced, Grid, Screen, Section } from "../components/layout";
import { TextField } from "../components/fields";
import { composeEdits, type TextEdit, type YamlDoc } from "../doc/yamlDoc";
import type { FileRule } from "../doc/model";
import { RpcFailure } from "../host/client";
import { useStore, useStudio, useT } from "../state/context";

const useStyles = makeStyles({
  panes: { display: "grid", gridTemplateColumns: "minmax(0, 1fr) minmax(0, 1fr)", gap: tokens.spacingHorizontalL },
  pane: { border: `1px solid ${tokens.colorNeutralStroke1}`, borderRadius: tokens.borderRadiusLarge, padding: tokens.spacingHorizontalM, display: "flex", flexDirection: "column", gap: tokens.spacingVerticalS, minWidth: 0 },
  paneH: { margin: 0, fontSize: tokens.fontSizeBase300, fontWeight: tokens.fontWeightSemibold },
  hint: { margin: 0, color: tokens.colorNeutralForeground2, fontSize: tokens.fontSizeBase200 },
  path: { color: tokens.colorNeutralForeground2, fontFamily: "var(--installo-font-mono, Consolas, monospace)", fontSize: tokens.fontSizeBase200, overflowWrap: "anywhere" },
  toolbar: { display: "flex", gap: tokens.spacingHorizontalS, flexWrap: "wrap" },
  dropOver: { outline: `2px dashed ${tokens.colorBrandStroke1}` },
  mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
  chips: { display: "flex", flexWrap: "wrap", gap: tokens.spacingHorizontalXS, listStyle: "none", margin: 0, padding: 0 },
  chip: { display: "inline-flex", alignItems: "center", gap: tokens.spacingHorizontalXXS, border: `1px solid ${tokens.colorNeutralStroke1}`, borderRadius: tokens.borderRadiusMedium, paddingInlineStart: tokens.spacingHorizontalS },
  preview: { maxHeight: "160px", overflow: "auto", margin: 0, paddingInlineStart: tokens.spacingHorizontalXL, fontFamily: "var(--installo-font-mono, Consolas, monospace)", fontSize: tokens.fontSizeBase200, direction: "ltr", textAlign: "left" },
  row: { display: "flex", gap: tokens.spacingHorizontalS, alignItems: "flex-end", flexWrap: "wrap" },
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

const isFolderLike = (src: string): boolean => /[\\/]$/.test(src) || (!/\.[A-Za-z0-9]{1,6}$/.test(src) && !/[*?]/.test(src));
const normTarget = (t: string): string => t.replace(/\\/g, "/").replace(/^\/+|\/+$/g, "");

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
      store.client.rpc<{ files?: Array<string | { path: string }> }>("installo/resolveFiles", { source: rule.source, exclude: rule.exclude }).then(
        (r) => {
          if (cancelled) return;
          const names = (r?.files ?? []).map((f) => (typeof f === "string" ? f : f.path));
          setP({ state: "ok", files: names.slice(0, 200), total: names.length });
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

function RuleEditor({ rule, total }: { rule: FileRule; total: number }) {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const preview = usePreview(rule);
  const i = rule.index;
  const [target, setTarget] = useState(rule.target);
  useEffect(() => setTarget(rule.target), [rule.target]);
  const commitTarget = () => {
    const v = normTarget(target);
    if (v === rule.target) return;
    store.edit((d) =>
      composeEdits(d.text, [convertShorthand(i, rule.source), (x) => (v === "" ? (x.has(["files", i, "target"]) ? x.remove(["files", i, "target"]) : []) : x.set(["files", i, "target"], v))]),
    );
  };
  return (
    <Section title={t("files.ruleTitle", { n: i + 1 })}>
      <Grid>
        <TextField path={rule.shorthand ? ["files", i] : ["files", i, "source"]} label={t("files.source")} helpKey="help.files.source" ltr required />
        <div data-path={`files.${i}.target`} onFocus={() => store.setActivePath(["files", i, "target"])}>
          <label htmlFor={`target-${i}`}><strong>{t("files.target")}</strong></label>
          <Input id={`target-${i}`} value={target} dir="ltr" style={{ width: "100%" }} className={styles.mono} onChange={(_, d) => setTarget(d.value)} onBlur={commitTarget} onKeyDown={(e) => e.key === "Enter" && commitTarget()} />
        </div>
      </Grid>
      <ExcludeList rule={rule} />
      <Advanced>
        {rule.shorthand ? <p className={styles.hint}>{t("files.shorthandNote")}</p> : <TextField path={["files", i, "feature"]} label={t("files.feature")} helpKey="help.files.feature" ltr />}
      </Advanced>
      <div className={styles.toolbar}>
        <Button icon={<ArrowUp16Regular />} disabled={i === 0} onClick={() => store.edit((d) => d.moveItem(["files"], i, i - 1))}>{t("common.moveUp")}</Button>
        <Button icon={<ArrowDown16Regular />} disabled={i >= total - 1} onClick={() => store.edit((d) => d.moveItem(["files"], i, i + 1))}>{t("common.moveDown")}</Button>
        <Button icon={<Delete16Regular />} onClick={() => store.edit((d) => d.removeItem(["files"], i))}>{t("files.removeRule")}</Button>
      </div>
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
    </Section>
  );
}

/** 7.3 Files: sources on disk (left) and the target layout (right); a rule joins them. */
export function FilesScreen() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const { files } = s.project;
  const [selected, setSelected] = useState<number | undefined>(undefined);
  const [extraFolders, setExtraFolders] = useState<string[]>([]);
  const [newFolder, setNewFolder] = useState("");
  const [dropTarget, setDropTarget] = useState<string | undefined>(undefined);

  const sources = useMemo(() => {
    const list: string[] = [];
    for (const f of files) if (f.source && !list.includes(f.source)) list.push(f.source);
    for (const p of s.pickedSources) if (!list.includes(p)) list.push(p);
    return list;
  }, [files, s.pickedSources]);

  const folders = useMemo(() => {
    const set = new Set<string>();
    for (const f of files) if (f.target) set.add(normTarget(f.target));
    for (const f of extraFolders) set.add(f);
    return [...set].sort();
  }, [files, extraFolders]);

  const rule = selected !== undefined ? files[selected] : undefined;
  const root = resolveInstallDir(s.project.installDir, s.project.product.manufacturer, s.project.product.name);

  const addRule = (source: string, target: string) => {
    const tgt = normTarget(target);
    if (files.some((f) => f.source === source && normTarget(f.target) === tgt)) {
      store.notify("info", t("files.ruleExists"));
      return;
    }
    store.edit((d) => d.insertItem(["files"], tgt ? { source, target: tgt } : { source }));
    setSelected(files.length);
  };

  const pick = (kind: "file" | "folder") => store.client.pickFiles(kind, true).then((paths) => store.addPickedSources(paths));

  const dropProps = (target: string) => ({
    onDragOver: (e: React.DragEvent) => {
      e.preventDefault();
      setDropTarget(target);
    },
    onDragLeave: () => setDropTarget(undefined),
    onDrop: (e: React.DragEvent) => {
      e.preventDefault();
      setDropTarget(undefined);
      const src = e.dataTransfer.getData("text/plain");
      if (src) addRule(src, target);
    },
  });

  const openItems = ["root", ...folders.map((f) => `folder:${f}`)];

  return (
    <Screen title={t("files.title")} intro={t("files.intro")}>
      <div className={styles.panes}>
        <section className={styles.pane} aria-label={t("files.sourceTitle")}>
          <h3 className={styles.paneH}>{t("files.sourceTitle")}</h3>
          <p className={styles.hint}>{t("files.sourceHint")}</p>
          <div className={styles.toolbar}>
            <Button icon={<FolderAdd16Regular />} onClick={() => void pick("folder")}>{t("files.addFolder")}</Button>
            <Button icon={<Document16Regular />} onClick={() => void pick("file")}>{t("files.addFiles")}</Button>
          </div>
          {sources.length === 0 ? (
            <p className={styles.hint}>{t("files.sourceEmpty")}</p>
          ) : (
            <Tree aria-label={t("files.sourceTitle")}>
              {sources.map((src) => (
                <TreeItem key={src} itemType="leaf" value={`src:${src}`} draggable onDragStart={(e: React.DragEvent) => e.dataTransfer.setData("text/plain", src)}>
                  <TreeItemLayout
                    iconBefore={isFolderLike(src) ? <Folder16Regular /> : <Document16Regular />}
                    actions={
                      <Menu>
                        <MenuTrigger disableButtonEnhancement>
                          <Button size="small" appearance="subtle" icon={<Add16Regular />} aria-label={t("files.addTo", { source: src })} />
                        </MenuTrigger>
                        <MenuPopover>
                          <MenuList>
                            <MenuItem onClick={() => addRule(src, "")}>{t("files.installFolder")}</MenuItem>
                            {folders.map((f) => (
                              <MenuItem key={f} onClick={() => addRule(src, f)}>{f}</MenuItem>
                            ))}
                          </MenuList>
                        </MenuPopover>
                      </Menu>
                    }
                  >
                    <span className={mergeClasses("ltr", styles.mono)}>{src}</span>
                  </TreeItemLayout>
                </TreeItem>
              ))}
            </Tree>
          )}
        </section>

        <section className={styles.pane} aria-label={t("files.targetTitle")}>
          <h3 className={styles.paneH}>{t("files.targetTitle")}</h3>
          <p className={styles.hint}>{t("files.targetHint")}</p>
          <Tree aria-label={t("files.targetTitle")} defaultOpenItems={openItems} key={openItems.join("|")}>
            <TreeItem itemType="branch" value="root" {...dropProps("")}>
              <TreeItemLayout iconBefore={<Folder16Regular />} className={dropTarget === "" ? styles.dropOver : undefined}>
                {t("files.installFolder")}
                <div className={mergeClasses(styles.path, "ltr")}>{root}</div>
              </TreeItemLayout>
              <Tree>
                {files.filter((f) => normTarget(f.target) === "").map((f) => (
                  <RuleLeaf key={`r${f.index}`} f={f} selected={selected === f.index} onSelect={setSelected} />
                ))}
                {folders.map((folder) => (
                  <TreeItem key={folder} itemType="branch" value={`folder:${folder}`} {...dropProps(folder)}>
                    <TreeItemLayout iconBefore={<Folder16Regular />} className={dropTarget === folder ? styles.dropOver : undefined}>
                      <span className={mergeClasses("ltr", styles.mono)}>{folder}</span>
                    </TreeItemLayout>
                    <Tree>
                      {files.filter((f) => normTarget(f.target) === folder).map((f) => (
                        <RuleLeaf key={`r${f.index}`} f={f} selected={selected === f.index} onSelect={setSelected} />
                      ))}
                    </Tree>
                  </TreeItem>
                ))}
              </Tree>
            </TreeItem>
          </Tree>
          <div className={styles.row}>
            <Input value={newFolder} dir="ltr" aria-label={t("files.newFolder")} placeholder={t("files.newFolderPlaceholder")} onChange={(_, d) => setNewFolder(d.value)} />
            <Button
              disabled={normTarget(newFolder) === ""}
              onClick={() => {
                setExtraFolders((x) => [...x, normTarget(newFolder)]);
                setNewFolder("");
              }}
            >
              {t("files.newFolder")}
            </Button>
          </div>
        </section>
      </div>

      {files.length === 0 && (
        <div>
          <p>{t("files.empty")}</p>
          <Button appearance="primary" onClick={() => store.edit((d) => d.insertItem(["files"], { source: "publish/" }))}>{t("files.emptyAction")}</Button>
        </div>
      )}
      {rule && <RuleEditor rule={rule} total={files.length} />}
    </Screen>
  );
}

function RuleLeaf({ f, selected, onSelect }: { f: FileRule; selected: boolean; onSelect: (i: number) => void }) {
  const t = useT();
  const styles = useStyles();
  return (
    <TreeItem itemType="leaf" value={`rule:${f.index}`} aria-current={selected ? "true" : undefined}>
      <TreeItemLayout
        iconBefore={isFolderLike(f.source) ? <Folder16Regular /> : <Document16Regular />}
        onClick={() => onSelect(f.index)}
        onKeyDown={(e: React.KeyboardEvent) => e.key === "Enter" && onSelect(f.index)}
        aria-label={t("files.ruleLabel", { source: f.source || "?", n: f.exclude.length })}
      >
        <span className={mergeClasses("ltr", styles.mono)}>{f.source || "?"}</span>
        {f.exclude.length > 0 && <span className={styles.hint}> {t("files.excludeCount", { count: f.exclude.length })}</span>}
      </TreeItemLayout>
    </TreeItem>
  );
}
