import { Button, Field, Select, makeStyles, tokens } from "@fluentui/react-components";
import { Add16Regular, Delete16Regular } from "@fluentui/react-icons";
import { SelectField, TextField } from "../../components/fields";
import { ItemCard, ItemList, moveActions } from "../../components/ItemCard";
import { Advanced, Grid } from "../../components/layout";
import { composeEdits, type PathSegment } from "../../doc/yamlDoc";
import { useStore, useStudio, useT } from "../../state/context";
import { space, typeScale } from "../../theme/tokens";
import { CommitField } from "../content/CommitField";
import { BoolField, ChoiceChecksField, MapEditor, NumberField, isObj, text } from "../system/parts";
import { DetectBuilder } from "./DetectBuilder";

const useStyles = makeStyles({
  hint: { margin: 0, color: tokens.colorNeutralForeground2, ...typeScale.body },
  kind: { maxWidth: "280px" },
  checks: { display: "flex", flexDirection: "column", gap: space.s1 },
  actions: { display: "flex", gap: space.s2, flexWrap: "wrap" },
  caption: { margin: 0, fontWeight: tokens.fontWeightSemibold },
});

const CHAIN: PathSegment[] = ["bundle", "chain"];
const PROPERTY_NAME = /^[A-Z_][A-Z0-9_.]{0,71}$/;
const WHEN_PROPERTY = /^[A-Z_][A-Z0-9_.]{0,71}(=.*)?$/;

type PackageType = "msi" | "msp" | "exe";

/** The type of a chain package: `type`, else the extension of its file or link (msi when unknown). */
export function packageType(item: Record<string, unknown>): PackageType {
  const declared = text(item.type);
  if (declared === "msi" || declared === "msp" || declared === "exe") return declared;
  const file = text(item.source) || text(item.url);
  const ext = /\.([A-Za-z]+)(?:[?#].*)?$/.exec(file)?.[1]?.toLowerCase();
  return ext === "msp" || ext === "exe" ? ext : "msi";
}

const parseCodes = (v: string): Array<number | string> =>
  v.split(",").map((x) => x.trim()).filter(Boolean).map((x) => (/^-?\d+$/.test(x) ? Number(x) : x));

/** The fields of one package of the chain (`bundle.chain[i]`). */
function PackageBody({ i, item }: { i: number; item: Record<string, unknown> }) {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const base: PathSegment[] = [...CHAIN, i];
  const at = (...rest: PathSegment[]): PathSegment[] => [...base, ...rest];
  const source: "source" | "url" = typeof item.url === "string" ? "url" : "source";
  const type = packageType(item);
  const changeSource = (next: string) => {
    if (next === source) return;
    store.edit((d) =>
      composeEdits(d.text, [
        (x) => (x.has(at(source)) ? x.remove(at(source), false) : []),
        (x) => (next !== "url" && x.has(at("sha256")) ? x.remove(at("sha256"), false) : []),
        (x) => x.set(at(next), ""),
      ]),
    );
  };
  const codes = (key: "successCodes" | "rebootCodes") => (Array.isArray(item[key]) ? (item[key] as unknown[]).join(", ") : "");
  const writeCodes = (key: "successCodes" | "rebootCodes") => (value: string) => {
    const list = parseCodes(value);
    store.edit((d) => (list.length === 0 ? (d.has(at(key)) ? d.remove(at(key), false) : []) : d.set(at(key), list)));
  };
  const detect = <DetectBuilder path={at("detect")} />;
  return (
    <>
      <TextField path={at("name")} label={t("chain.name")} helpKey="help.chain.name" required />
      <div className={styles.kind}>
        <Field label={t("chain.sourceKind")}>
          <Select value={source} onChange={(_, d) => changeSource(d.value)}>
            <option value="source">{t("chain.sourceFile")}</option>
            <option value="url">{t("chain.sourceUrl")}</option>
          </Select>
        </Field>
      </div>
      <Grid>
        <TextField path={at(source)} label={t(source === "url" ? "chain.url" : "chain.file")} helpKey={source === "url" ? "help.chain.url" : "help.chain.file"} ltr required placeholder={source === "url" ? "https://" : "agent/out/Agent.msi"} />
        {source === "url" && <TextField path={at("sha256")} label={t("chain.sha256")} helpKey="help.chain.sha256" ltr required placeholder="64 hex characters" />}
        <SelectField path={at("type")} label={t("chain.type")} helpKey="help.chain.type" options={(["msi", "msp", "exe"] as const).map((x) => ({ value: x, label: x }))} emptyLabel={t("chain.typeAuto")} />
      </Grid>
      <Grid>
        <TextField path={at("arguments")} label={t(type === "exe" ? "chain.arguments" : "chain.msiArguments")} helpKey={type === "exe" ? "help.chain.arguments" : "help.chain.msiArguments"} ltr placeholder={type === "exe" ? "/S" : undefined} />
        {type === "exe" && <TextField path={at("uninstallArguments")} label={t("chain.uninstallArguments")} helpKey="help.chain.uninstallArguments" ltr placeholder="/S /uninstall" />}
      </Grid>
      <BoolField path={at("vital")} label={t("chain.vital")} helpKey="help.chain.vital" defaultValue />
      {type === "exe" && detect}
      <Advanced>
        <Grid>
          <TextField path={at("id")} label={t("chain.id")} helpKey="help.chain.id" ltr />
          {type === "exe" && <TextField path={at("repairArguments")} label={t("chain.repairArguments")} helpKey="help.chain.repairArguments" ltr />}
        </Grid>
        {type === "msi" && <BoolField path={at("visible")} label={t("chain.visible")} helpKey="help.chain.visible" />}
        {type !== "exe" && (
          <>
            <p className={styles.caption}>{t("chain.properties")}</p>
            <MapEditor
              path={at("properties")}
              listLabel={t("chain.properties")}
              emptyText={t("chain.propertiesEmpty")}
              addLabel={t("chain.propertyAdd")}
              newName="NAME"
              nameLabel={t("chain.propertyName")}
              valueLabel={t("chain.propertyValue")}
              nameHelp="help.chain.propertyName"
              namePattern={PROPERTY_NAME}
              nameInvalid={t("chain.propertyInvalid")}
              rowLabel={(name) => t("chain.propertyRow", { name })}
              removeLabel={(name) => t("chain.propertyRemove", { name })}
            />
          </>
        )}
        <p className={styles.caption}>{t("chain.when")}</p>
        <p className={styles.hint}>{t("chain.whenHint")}</p>
        <ChoiceChecksField path={at("when", "arch")} label={t("chain.whenArch")} helpKey="help.chain.whenArch" options={["x86", "x64", "arm64"].map((x) => ({ value: x, label: x }))} />
        <Grid>
          <NumberField path={at("when", "minOsBuild")} label={t("chain.whenMinOsBuild")} helpKey="help.chain.whenMinOsBuild" min={1} max={999999} invalidText={t("chain.whenMinOsBuildInvalid")} />
          <TextField path={at("when", "property")} label={t("chain.whenProperty")} helpKey="help.chain.whenProperty" ltr placeholder="TOOLS=1" validate={(v) => (v !== "" && !WHEN_PROPERTY.test(v) ? t("chain.whenPropertyInvalid") : undefined)} />
        </Grid>
        <Grid>
          <CommitField path={at("successCodes")} label={t("chain.successCodes")} helpKey="help.chain.successCodes" ltr value={codes("successCodes")} onCommit={writeCodes("successCodes")} placeholder="0, 3010, 1641" />
          <CommitField path={at("rebootCodes")} label={t("chain.rebootCodes")} helpKey="help.chain.rebootCodes" ltr value={codes("rebootCodes")} onCommit={writeCodes("rebootCodes")} placeholder="3010, 1641" />
        </Grid>
        {type !== "exe" && detect}
      </Advanced>
    </>
  );
}

/** The chain of setup.exe (YAML `bundle.chain`): other msi, msp and exe packages, and `product` for the main MSI, in install order. */
export function ChainSection() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const raw = s.doc.get(CHAIN);
  const items: unknown[] = Array.isArray(raw) ? raw : [];
  const hasProduct = items.includes("product");
  const move = (from: number, to: number) => store.edit((d) => d.moveItem(CHAIN, from, to));
  const addProduct = () => store.edit((d) => d.insertItem(CHAIN, "product"));
  return (
    <div className={styles.checks} role="group" aria-label={t("chain.title")}>
      <p className={styles.caption}>{t("chain.title")}</p>
      <p className={styles.hint}>{t("chain.intro")}</p>
      <ItemList label={t("chain.title")} addLabel={t("chain.add")} onAdd={() => store.edit((d) => d.insertItem(CHAIN, { name: t("chain.newName"), source: "" }))} empty={t("chain.empty")} note={items.length > 0 && !hasProduct ? t("chain.productLast") : undefined}>
        {items.map((item, i) => {
          if (item === "product") {
            const title = t("chain.product");
            return (
              <ItemCard key={i} title={title} summary={t("chain.productSummary")} collapsible={false} actions={[...moveActions(i, items.length, move, t, title), { id: "remove", label: t("chain.remove", { name: title }), icon: <Delete16Regular />, onClick: () => store.edit((d) => d.removeItem(CHAIN, i)) }]} />
            );
          }
          const o = isObj(item) ? item : {};
          const title = text(o.name) || t("chain.card", { n: i + 1 });
          return (
            <ItemCard
              key={i}
              title={title}
              summary={packageType(o)}
              collapsible
              defaultExpanded
              actions={[...moveActions(i, items.length, move, t, title), { id: "remove", label: t("chain.remove", { name: title }), icon: <Delete16Regular />, onClick: () => store.edit((d) => d.removeItem(CHAIN, i)) }]}
            >
              <PackageBody i={i} item={o} />
            </ItemCard>
          );
        })}
      </ItemList>
      {!hasProduct && (
        <div className={styles.actions}>
          <Button icon={<Add16Regular />} onClick={addProduct}>
            {t("chain.addProduct")}
          </Button>
        </div>
      )}
    </div>
  );
}
