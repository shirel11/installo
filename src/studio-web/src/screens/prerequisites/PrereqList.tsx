import { Button, Checkbox, Field, Input, Select, makeStyles, tokens } from "@fluentui/react-components";
import { useState } from "react";
import { Delete16Regular } from "@fluentui/react-icons";
import { BoolField } from "../system/parts";
import { SelectField, TextField } from "../../components/fields";
import { ItemCard, ItemList, moveActions } from "../../components/ItemCard";
import { Advanced, Grid } from "../../components/layout";
import { composeEdits, type YamlDoc } from "../../doc/yamlDoc";
import { useStore, useStudio, useT } from "../../state/context";
import { space, typeScale } from "../../theme/tokens";
import { CommitField } from "../content/CommitField";
import { catalogEntry, readPrereqs, type PrereqItem } from "./catalog";
import { DetectBuilder } from "./DetectBuilder";

const useStyles = makeStyles({
  hint: { margin: 0, color: tokens.colorNeutralForeground2, ...typeScale.body },
  kind: { maxWidth: "280px" },
  checks: { display: "flex", flexDirection: "column", gap: space.s1 },
});

/** A catalog entry written as a plain string becomes `{ id }` so a flag can be added. */
const toObject = (index: number, id: string) => (d: YamlDoc) => (typeof d.get(["prerequisites", index]) === "string" ? d.replace(["prerequisites", index], { id }) : []);

function CatalogBody({ item }: { item: PrereqItem }) {
  const store = useStore();
  const t = useT();
  const { doc } = useStudio();
  const o = doc.get(["prerequisites", item.index]);
  const flag = (key: string) => typeof o === "object" && o !== null && (o as Record<string, unknown>)[key] === true;
  const setFlag = (key: string, on: boolean) =>
    store.edit((d) => composeEdits(d.text, [toObject(item.index, item.id), (x) => (on ? x.set(["prerequisites", item.index, key], true) : x.has(["prerequisites", item.index, key]) ? x.remove(["prerequisites", item.index, key], false) : [])]));
  return (
    <>
      <Checkbox label={t("prq.optional")} checked={flag("optional")} onChange={(_, d) => setFlag("optional", !!d.checked)} />
      <Advanced>
        <Checkbox label={t("prq.verifyAfterReboot")} checked={flag("verifyAfterReboot")} onChange={(_, d) => setFlag("verifyAfterReboot", !!d.checked)} />
      </Advanced>
    </>
  );
}

/** Hashes a local copy of the download with the server (`installo/hashFile`) and writes the result into `sha256`. The path is not saved. */
function Sha256Compute({ index }: { index: number }) {
  const store = useStore();
  const t = useT();
  const [file, setFile] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const compute = () => {
    const uri = store.getState().uri;
    setBusy(true);
    setError("");
    store.client.rpc<{ sha256: string; size: number }>("installo/hashFile", { ...(uri ? { uri } : {}), path: file.trim() }).then(
      (r) => {
        setBusy(false);
        store.setField(["prerequisites", index, "sha256"], r.sha256);
      },
      (e: unknown) => {
        setBusy(false);
        setError(t("prq.hashFailed", { message: e instanceof Error ? e.message : String(e) }));
      },
    );
  };
  return (
    <Field label={t("prq.hashFile")} hint={t("prq.hashFileHint")} validationMessage={error || undefined} validationState={error ? "error" : "none"}>
      <Input
        dir="ltr"
        value={file}
        placeholder="redist/setup.exe"
        onChange={(_, d) => setFile(d.value)}
        contentAfter={
          <Button size="small" appearance="subtle" disabled={busy || file.trim() === ""} onClick={compute}>
            {t("prq.hashCompute")}
          </Button>
        }
      />
    </Field>
  );
}

const parseCodes = (v: string): Array<number | string> =>
  v.split(",").map((x) => x.trim()).filter(Boolean).map((x) => (/^-?\d+$/.test(x) ? Number(x) : x));

function CustomBody({ item }: { item: PrereqItem }) {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const { doc } = useStudio();
  const i = item.index;
  const o = (doc.get(["prerequisites", i]) ?? {}) as Record<string, unknown>;
  const source: "source" | "url" | "driver" = typeof o.url === "string" ? "url" : typeof o.driver === "string" ? "driver" : "source";
  const changeSource = (next: string) => {
    if (next === source) return;
    store.edit((d) =>
      composeEdits(d.text, [
        (x) => (x.has(["prerequisites", i, source]) ? x.remove(["prerequisites", i, source], false) : []),
        (x) => (next !== "url" && x.has(["prerequisites", i, "sha256"]) ? x.remove(["prerequisites", i, "sha256"], false) : []),
        (x) => x.set(["prerequisites", i, next], ""),
      ]),
    );
  };
  const codes = (key: "successCodes" | "rebootCodes") => {
    const v = o[key];
    return Array.isArray(v) ? v.join(", ") : "";
  };
  const writeCodes = (key: "successCodes" | "rebootCodes") => (value: string) => {
    const list = parseCodes(value);
    store.edit((d) => (list.length === 0 ? (d.has(["prerequisites", i, key]) ? d.remove(["prerequisites", i, key], false) : []) : d.set(["prerequisites", i, key], list)));
  };
  return (
    <>
      <TextField path={["prerequisites", i, "name"]} label={t("prq.name")} helpKey="help.prq.name" required />
      <div className={styles.kind}>
        <Field label={t("prq.sourceKind")}>
          <Select value={source} onChange={(_, d) => changeSource(d.value)}>
            <option value="source">{t("prq.sourceFile")}</option>
            <option value="url">{t("prq.sourceUrl")}</option>
            <option value="driver">{t("prq.sourceDriver")}</option>
          </Select>
        </Field>
      </div>
      <Grid>
        <TextField path={["prerequisites", i, source]} label={t(source === "url" ? "prq.url" : source === "driver" ? "prq.driver" : "prq.file")} helpKey={source === "url" ? "help.prq.url" : source === "driver" ? "help.prq.driver" : "help.prq.file"} ltr required placeholder={source === "url" ? "https://" : source === "driver" ? "drivers/device.inf" : "redist/setup.exe"} />
        {source === "url" && <TextField path={["prerequisites", i, "sha256"]} label={t("prq.sha256")} helpKey="help.prq.sha256" ltr required placeholder="64 hex characters" />}
        {source === "url" && <Sha256Compute index={i} />}
      </Grid>
      {source !== "driver" && <TextField path={["prerequisites", i, "arguments"]} label={t("prq.arguments")} helpKey="help.prq.arguments" ltr placeholder="/quiet /norestart" />}
      <DetectBuilder path={["prerequisites", i, "detect"]} />
      <Advanced>
        <Grid>
          <CommitField path={["prerequisites", i, "successCodes"]} label={t("prq.successCodes")} helpKey="help.prq.successCodes" ltr value={codes("successCodes")} onCommit={writeCodes("successCodes")} placeholder="0, 1638" />
          <CommitField path={["prerequisites", i, "rebootCodes"]} label={t("prq.rebootCodes")} helpKey="help.prq.rebootCodes" ltr value={codes("rebootCodes")} onCommit={writeCodes("rebootCodes")} placeholder="3010" />
          <SelectField path={["prerequisites", i, "type"]} label={t("prq.type")} helpKey="help.prq.type" options={[{ value: "exe", label: "exe" }, { value: "msi", label: "msi" }, { value: "msu", label: "msu" }]} emptyLabel={t("prq.typeAuto")} />
        </Grid>
        <div className={styles.checks}>
          <BoolField path={["prerequisites", i, "optional"]} label={t("prq.optional")} />
          <BoolField path={["prerequisites", i, "requiresAdmin"]} label={t("prq.requiresAdmin")} defaultValue />
          <BoolField path={["prerequisites", i, "verifyAfterReboot"]} label={t("prq.verifyAfterReboot")} />
        </div>
      </Advanced>
    </>
  );
}

/** What is already required: catalog entries (compact) and custom entries (full form), with one add button for custom software. */
export function PrereqList() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const items = readPrereqs(s.project.raw);
  return (
    <ItemList label={t("prq.listTitle")} addLabel={t("prq.addCustom")} onAdd={() => store.edit((d) => d.insertItem(["prerequisites"], { name: t("prq.newName"), source: "" }))} empty={t("prq.empty")}>
      {items.map((item) => {
        const cat = item.kind === "catalog" ? catalogEntry(item.id) : undefined;
        const title = item.kind === "catalog" ? (cat?.name ?? item.id) : item.id || t("prq.customCard", { n: item.index + 1 });
        return (
          <ItemCard
            key={item.index}
            title={title}
            summary={item.kind === "catalog" ? (cat ? t(cat.desc) : undefined) : t("prq.customSummary")}
            ltrTitle={item.kind === "catalog"}
            collapsible
            defaultExpanded
            actions={[...moveActions(item.index, items.length, (from, to) => store.edit((d) => d.moveItem(["prerequisites"], from, to)), t, title), { id: "remove", label: t("prq.remove", { name: title }), icon: <Delete16Regular />, onClick: () => store.edit((d) => d.removeItem(["prerequisites"], item.index)) }]}
          >
            {item.kind === "catalog" ? <CatalogBody item={item} /> : <CustomBody item={item} />}
          </ItemCard>
        );
      })}
    </ItemList>
  );
}
