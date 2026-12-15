import { Button, Input, Select, Tree, TreeItem, TreeItemLayout, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { Add16Regular, ArrowUpload16Regular, Delete16Regular, Key16Regular } from "@fluentui/react-icons";
import { useEffect, useMemo, useRef, useState } from "react";
import { EmptyState } from "../../components/EmptyState";
import { IconButton } from "../../components/IconButton";
import { Advanced, Grid, Screen, Section } from "../../components/layout";
import { SelectField, TextField, pathKey } from "../../components/fields";
import { composeEdits } from "../../doc/yamlDoc";
import type { StringKey } from "../../i18n";
import { useStore, useStudio, useT } from "../../state/context";
import { space, typeScale } from "../../theme/tokens";
import { CellInput, CellSelect, joinSummary, str } from "./kit";
import { ListSection, TriStateField, useItems } from "./parts";
import { decodeReg, parseReg } from "./regImport";

const ROOTS = ["HKLM", "HKCU", "HKCR", "HKU", "HKMU"] as const;
const TYPES: ReadonlyArray<{ value: string; label: StringKey }> = [
  { value: "expandString", label: "reg.type.expand" },
  { value: "dword", label: "reg.type.dword" },
  { value: "qword", label: "reg.type.qword" },
  { value: "multiString", label: "reg.type.multi" },
  { value: "binary", label: "reg.type.binary" },
];

const useStyles = makeStyles({
  split: { display: "grid", gridTemplateColumns: "minmax(220px, 300px) minmax(0, 1fr)", gap: space.s5, alignItems: "start", "@media (max-width: 800px)": { gridTemplateColumns: "minmax(0, 1fr)" } },
  side: { display: "flex", flexDirection: "column", gap: space.s3, minWidth: 0 },
  tree: { borderInlineEndWidth: "1px", borderInlineEndStyle: "solid", borderInlineEndColor: tokens.colorNeutralStroke2, paddingInlineEnd: space.s2, maxHeight: "420px", overflowY: "auto" },
  node: { ...typeScale.body, paddingInline: space.s1, borderRadius: tokens.borderRadiusSmall, fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
  nodeSelected: { backgroundColor: tokens.colorSubtleBackgroundSelected, fontWeight: 600 },
  addKey: { display: "grid", gridTemplateColumns: "88px minmax(0, 1fr) auto", gap: space.s2, alignItems: "center" },
  main: { display: "flex", flexDirection: "column", gap: space.s3, minWidth: 0 },
  keyHead: { display: "flex", alignItems: "center", gap: space.s2 },
  keyName: { ...typeScale.bodyStrong, overflowWrap: "anywhere", flexGrow: 1, margin: 0, fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
  table: { width: "100%", borderCollapse: "collapse", tableLayout: "fixed" },
  th: { textAlign: "start", ...typeScale.caption, color: tokens.colorNeutralForeground2, paddingBlock: space.s1, paddingInline: space.s1 },
  td: { paddingBlock: space.s1, paddingInline: space.s1, verticalAlign: "middle" },
  colName: { width: "28%" },
  colType: { width: "26%" },
  colAct: { width: "44px" },
  row: { display: "flex", gap: space.s2, alignItems: "center", flexWrap: "wrap" },
  note: { margin: 0, ...typeScale.body, color: tokens.colorNeutralForeground2 },
});

interface Node {
  id: string;
  label: string;
  children: Node[];
}

/** Builds the key tree: one root per hive, one level per backslash. */
function buildTree(keys: readonly string[]): Node[] {
  const roots: Node[] = [];
  for (const full of keys) {
    const parts = full.split("\\").filter((p) => p !== "");
    let level = roots;
    let id = "";
    for (const part of parts) {
      id = id === "" ? part : `${id}\\${part}`;
      let node = level.find((n) => n.id === id);
      if (!node) {
        node = { id, label: part, children: [] };
        level.push(node);
      }
      level = node.children;
    }
  }
  return roots;
}

const branchIds = (nodes: readonly Node[]): string[] => nodes.flatMap((n) => (n.children.length > 0 ? [n.id, ...branchIds(n.children)] : []));
const fullKey = (it: Record<string, unknown>): string => `${str(it.root)}\\${str(it.key)}`.replace(/\\+$/, "");

/** Registry values as a tree of keys on the left and the values of the selected key on the right. */
function RegistryTree() {
  const t = useT();
  const store = useStore();
  const styles = useStyles();
  const items = useItems("registry");
  const [selected, setSelected] = useState<string | undefined>(undefined);
  const [pending, setPending] = useState<string[]>([]);
  const [collapsed, setCollapsed] = useState<string[]>([]);
  const [newRoot, setNewRoot] = useState<string>("HKLM");
  const [newKey, setNewKey] = useState("");
  const [report, setReport] = useState<string | undefined>(undefined);
  const file = useRef<HTMLInputElement>(null);
  const { focusPath, focusToken } = useStudio();

  // "Go to field" for a registry value selects the key it lives in.
  useEffect(() => {
    if (focusPath?.[0] !== "registry" || typeof focusPath[1] !== "number") return;
    const it = items[focusPath[1]];
    if (it && fullKey(it).includes("\\")) setSelected(fullKey(it));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [focusToken]);

  const keys = useMemo(() => {
    const all = items.map(fullKey).filter((k) => k.includes("\\"));
    for (const p of pending) if (!all.includes(p)) all.push(p);
    return [...new Set(all)].sort((a, b) => a.localeCompare(b));
  }, [items, pending]);
  const tree = useMemo(() => buildTree(keys), [keys]);
  const branches = useMemo(() => branchIds(tree), [tree]);
  const openItems = new Set(branches.filter((b) => !collapsed.includes(b)));
  const current = selected && keys.includes(selected) ? selected : keys[0];
  const rows = items.map((it, i) => ({ it, i })).filter(({ it }) => fullKey(it) === current);
  const [root, ...rest] = (current ?? "").split("\\");

  const addKey = () => {
    const path = newKey.trim().replace(/^\\+|\\+$/g, "");
    if (path === "") return;
    const id = `${newRoot}\\${path}`;
    setPending((p) => (p.includes(id) ? p : [...p, id]));
    setSelected(id);
    setNewKey("");
  };
  const addValue = () => {
    if (!current) return;
    const hasDefault = rows.some(({ it }) => str(it.name) === "");
    store.edit((d) => d.insertItem(["registry"], { root, key: rest.join("\\"), ...(hasDefault ? { name: "NewValue" } : {}), value: "" }));
  };
  const removeKey = () => {
    if (!current) return;
    const idx = rows.map(({ i }) => i).sort((a, b) => b - a);
    setPending((p) => p.filter((k) => k !== current));
    if (idx.length > 0) store.edit((d) => composeEdits(d.text, idx.map((i) => (x) => x.removeItem(["registry"], i))));
  };

  const onFile = (f: File | undefined) => {
    if (!f) return;
    const reader = new FileReader();
    reader.onload = () => {
      const parsed = parseReg(decodeReg(reader.result as ArrayBuffer));
      const have = new Set(items.map((it) => `${fullKey(it)}\u0000${str(it.name)}`));
      const fresh = parsed.entries.filter((e) => !have.has(`${e.root}\\${e.key}\u0000${e.name ?? ""}`));
      if (fresh.length > 0) {
        store.edit((d) => composeEdits(d.text, fresh.map((e) => (x) => x.insertItem(["registry"], e))));
        setSelected(`${fresh[0]!.root}\\${fresh[0]!.key}`);
      }
      setReport(t("reg.import.done", { added: fresh.length, same: parsed.entries.length - fresh.length, skipped: parsed.skipped }));
    };
    reader.readAsArrayBuffer(f);
  };

  const importButton = (
    <>
      <Button icon={<ArrowUpload16Regular />} onClick={() => file.current?.click()}>
        {t("reg.import")}
      </Button>
      <input ref={file} type="file" accept=".reg,text/plain" hidden aria-label={t("reg.import.file")} onChange={(e) => { onFile(e.target.files?.[0]); e.target.value = ""; }} />
    </>
  );

  const addKeyForm = (
    <div className={styles.addKey} role="group" aria-label={t("reg.addKey")}>
      <Select size="small" aria-label={t("reg.root")} value={newRoot} onChange={(_, d) => setNewRoot(d.value)}>
        {ROOTS.map((r) => (
          <option key={r} value={r}>
            {r}
          </option>
        ))}
      </Select>
      <Input size="small" aria-label={t("reg.key")} placeholder="Software\Acme\Agent" dir="ltr" value={newKey} onChange={(_, d) => setNewKey(d.value)} onKeyDown={(e) => { if (e.key === "Enter") addKey(); }} />
      <Button size="small" icon={<Add16Regular />} disabled={newKey.trim() === ""} onClick={addKey}>
        {t("reg.addKey")}
      </Button>
    </div>
  );

  if (keys.length === 0) {
    return (
      <div className={styles.side}>
        <EmptyState text={t("reg.empty")} />
        {addKeyForm}
        <div className={styles.row}>{importButton}</div>
        {report && <p className={styles.note} role="status">{report}</p>}
      </div>
    );
  }

  const renderNode = (n: Node) =>
    n.children.length > 0 ? (
      <TreeItem key={n.id} itemType="branch" value={n.id} onClick={() => n.id.includes("\\") && setSelected(n.id)}>
        <TreeItemLayout iconBefore={<Key16Regular />}>
          <span className={mergeClasses(styles.node, n.id === current && styles.nodeSelected)}>{n.label}</span>
        </TreeItemLayout>
        <Tree>{n.children.map(renderNode)}</Tree>
      </TreeItem>
    ) : (
      <TreeItem key={n.id} itemType="leaf" value={n.id} onClick={() => setSelected(n.id)}>
        <TreeItemLayout iconBefore={<Key16Regular />}>
          <span className={mergeClasses(styles.node, n.id === current && styles.nodeSelected)}>{n.label}</span>
        </TreeItemLayout>
      </TreeItem>
    );

  return (
    <div className={styles.split}>
      <div className={styles.side}>
        <div className={styles.tree}>
          <Tree aria-label={t("reg.tree")} openItems={openItems} onOpenChange={(_, d) => setCollapsed(branches.filter((b) => !d.openItems.has(b)))}>
            {tree.map(renderNode)}
          </Tree>
        </div>
        {addKeyForm}
        <div className={styles.row}>{importButton}</div>
        {report && <p className={styles.note} role="status">{report}</p>}
      </div>
      <div className={styles.main} role="group" aria-label={t("reg.values")}>
        <div className={styles.keyHead}>
          <h4 className={styles.keyName} aria-label={current}>
            <span data-path={rows[0] ? pathKey(["registry", rows[0].i, "root"]) : undefined}>{root}</span>
            {"\\"}
            <span data-path={rows[0] ? pathKey(["registry", rows[0].i, "key"]) : undefined}>{rest.join("\\")}</span>
          </h4>
          <IconButton label={t("reg.removeKey", { name: current ?? "" })} icon={<Delete16Regular />} onClick={removeKey} />
        </div>
        {rows.length === 0 ? (
          <EmptyState text={t("reg.noValues")} />
        ) : (
          <table className={styles.table} aria-label={t("reg.values")}>
            <thead>
              <tr>
                <th scope="col" className={mergeClasses(styles.th, styles.colName)}>{t("reg.name")}</th>
                <th scope="col" className={mergeClasses(styles.th, styles.colType)}>{t("reg.type")}</th>
                <th scope="col" className={styles.th}>{t("reg.value")}</th>
                <th scope="col" className={styles.colAct}><span className="sr-only">{t("common.remove")}</span></th>
              </tr>
            </thead>
            <tbody>
              {rows.map(({ it, i }) => {
                const label = str(it.name) || t("reg.default");
                return (
                  <tr key={i}>
                    <td className={styles.td}><CellInput path={["registry", i, "name"]} label={t("reg.nameOf", { name: label })} placeholder={t("reg.default")} ltr /></td>
                    <td className={styles.td}><CellSelect path={["registry", i, "type"]} label={t("reg.typeOf", { name: label })} emptyLabel={t("reg.type.string")} options={TYPES.map((x) => ({ value: x.value, label: t(x.label) }))} /></td>
                    <td className={styles.td}><CellInput path={["registry", i, "value"]} label={t("reg.valueOf", { name: label })} ltr optional={false} /></td>
                    <td className={styles.td}><IconButton label={t("system.remove", { name: label })} icon={<Delete16Regular />} onClick={() => store.edit((d) => d.removeItem(["registry"], i))} /></td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        )}
        <div className={styles.row}>
          <Button icon={<Add16Regular />} onClick={addValue}>
            {t("reg.add")}
          </Button>
        </div>
        {rows.length > 0 && (
          <Advanced>
            {rows.map(({ it, i }) => (
              <Grid key={i}>
                <TextField path={["registry", i, "feature"]} label={t("reg.featureOf", { name: str(it.name) || t("reg.default") })} helpKey="help.registry.feature" ltr />
              </Grid>
            ))}
          </Advanced>
        )}
      </div>
    </div>
  );
}

const ACTION_LABEL: Record<string, StringKey> = { set: "env.sum.set", append: "env.sum.append", prepend: "env.sum.prepend" };

/** Registry and environment variables. */
export function RegistryPage() {
  const t = useT();
  const store = useStore();
  return (
    <Screen title={t("nav.registry")} intro={t("page.registry.intro")}>
      <Section title={t("reg.section")} description={t("reg.sectionNote")}>
        <RegistryTree />
      </Section>
      <ListSection
        section="environment"
        title={t("env.section")}
        emptyText={t("env.empty")}
        addLabel={t("env.add")}
        newItem={() => ({ name: "", value: "" })}
        cardTitle={(it, i) => str(it.name) || t("env.card", { n: i + 1 })}
        summary={(it) => joinSummary(t(ACTION_LABEL[str(it.action) || "set"] ?? "env.sum.set"), str(it.value))}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(_, i) => (
          <>
            <Grid>
              <TextField path={["environment", i, "name"]} label={t("env.name")} helpKey="help.environment.name" ltr required />
              <TextField path={["environment", i, "value"]} label={t("env.value")} helpKey="help.environment.value" ltr required />
              <SelectField
                path={["environment", i, "action"]}
                label={t("env.action")}
                helpKey="help.environment.action"
                options={[
                  { value: "set", label: t("env.actionSet") },
                  { value: "append", label: t("env.actionAppend") },
                  { value: "prepend", label: t("env.actionPrepend") },
                ]}
              />
            </Grid>
            <Advanced>
              <TriStateField
                path={["environment", i, "system"]}
                label={t("env.system")}
                helpKey="help.environment.system"
                options={[
                  { value: "", label: t("env.systemDefault") },
                  { value: "true", label: t("env.systemMachine") },
                  { value: "false", label: t("env.systemUser") },
                ]}
              />
            </Advanced>
          </>
        )}
      </ListSection>
      <div>
        <Button appearance="subtle" icon={<Add16Regular />} onClick={() => store.edit((d) => d.insertItem(["environment"], { name: "PATH", value: "[INSTALLDIR]", action: "append" }))}>
          {t("env.addPath")}
        </Button>
      </div>
    </Screen>
  );
}
