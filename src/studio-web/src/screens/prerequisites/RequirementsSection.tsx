import { Field, Select, makeStyles, tokens } from "@fluentui/react-components";
import { Advanced, Grid, Section } from "../../components/layout";
import { FieldShell, SelectField, TextField } from "../../components/fields";
import { composeEdits } from "../../doc/yamlDoc";
import { useStore, useStudio, useT } from "../../state/context";
import { useProductName } from "../../state/references";
import { space, typeScale } from "../../theme/tokens";
import { BoolField, ListSection, text, useItemsAt } from "../system/parts";

const useStyles = makeStyles({
  preview: { margin: 0, ...typeScale.caption, color: tokens.colorNeutralForeground2, paddingInlineStart: space.s3, borderInlineStartWidth: "2px", borderInlineStartStyle: "solid", borderInlineStartColor: tokens.colorNeutralStroke2, maxWidth: "70ch" },
  previewLabel: { fontWeight: 600 },
  kind: { maxWidth: "280px" },
  stack: { display: "flex", flexDirection: "column", gap: space.s3 },
});

/** Friendly names of the Windows aliases of `requirements.windows`. */
export const WINDOWS_NAMES: Array<{ value: string; name: string }> = [
  { value: "7", name: "Windows 7" },
  { value: "8", name: "Windows 8" },
  { value: "8.1", name: "Windows 8.1" },
  { value: "10", name: "Windows 10" },
  { value: "11", name: "Windows 11" },
  { value: "server2008r2", name: "Windows Server 2008 R2" },
  { value: "server2012", name: "Windows Server 2012" },
  { value: "server2012r2", name: "Windows Server 2012 R2" },
  { value: "server2016", name: "Windows Server 2016" },
  { value: "server2019", name: "Windows Server 2019" },
  { value: "server2022", name: "Windows Server 2022" },
  { value: "server2025", name: "Windows Server 2025" },
];

const MEMORY_MB = [1024, 2048, 4096, 8192, 16384];

/** What the end user reads when a requirement fails (the build's default English message, with the product name filled in). */
function Preview({ message }: { message: string }) {
  const t = useT();
  const styles = useStyles();
  return (
    <p className={styles.preview}>
      <span className={styles.previewLabel}>{t("req.previewLabel")} </span>
      {message}
    </p>
  );
}

type Kind = "registry" | "file" | "product";
const kindOf = (it: Record<string, unknown>): Kind => (typeof it.file === "string" ? "file" : typeof it.product === "string" ? "product" : "registry");

/** One "must be installed" entry. */
function InstalledBody({ item, index, productName }: { item: Record<string, unknown>; index: number; productName: string }) {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const kind = kindOf(item);
  const base = ["requirements", "installed", index] as const;
  const name = text(item.name) || t("req.thisSoftware");
  const minVersion = text(item.minVersion);
  const must = item.present !== false;
  const message = text(item.message) || (must ? (minVersion ? t("req.msgPresentVersion", { product: productName, name, version: minVersion }) : t("req.msgPresent", { product: productName, name })) : t("req.msgAbsent", { product: productName, name }));
  const changeKind = (next: string) => {
    if (next === kind) return;
    store.edit((d) => composeEdits(d.text, [(x) => (x.has([...base, kind]) ? x.remove([...base, kind], false) : []), (x) => x.set([...base, next], "")]));
  };
  return (
    <>
      <Grid>
        <TextField path={[...base, "name"]} label={t("req.itemName")} helpKey="help.req.itemName" required placeholder="Contoso Runtime" />
        <FieldShell path={[...base, "present"]} label={t("req.presence")} helpKey="help.req.present">
          <Select value={must ? "true" : "false"} onChange={(_, d) => store.edit((x) => (d.value === "true" ? (x.has([...base, "present"]) ? x.remove([...base, "present"], false) : []) : x.set([...base, "present"], false)))}>
            <option value="true">{t("req.mustBeInstalled")}</option>
            <option value="false">{t("req.mustNotBeInstalled")}</option>
          </Select>
        </FieldShell>
      </Grid>
      <div className={styles.kind}>
        <Field label={t("req.how")}>
          <Select value={kind} onChange={(_, d) => changeKind(d.value)}>
            <option value="registry">{t("req.byRegistry")}</option>
            <option value="file">{t("req.byFile")}</option>
            <option value="product">{t("req.byProduct")}</option>
          </Select>
        </Field>
      </div>
      <Grid>
        <TextField path={[...base, kind]} label={t(kind === "registry" ? "req.registry" : kind === "file" ? "req.file" : "req.product")} helpKey={kind === "registry" ? "help.req.registry" : kind === "file" ? "help.req.file" : "help.req.product"} ltr required placeholder={kind === "registry" ? "HKLM\\Software\\Contoso\\Runtime@Version" : kind === "file" ? "[ProgramFilesFolder]Contoso\\tool.exe" : "{00000000-0000-0000-0000-000000000000}"} />
        <TextField path={[...base, "minVersion"]} label={t("req.minVersion")} helpKey="help.req.minVersion" ltr placeholder="2.0" />
      </Grid>
      <Preview message={message} />
      <Advanced>
        <TextField path={[...base, "message"]} label={t("req.ownMessage")} helpKey="help.req.message" />
      </Advanced>
    </>
  );
}

/** `requirements`: what the computer must have before the install starts, each with the message the end user will read. */
export function RequirementsSection() {
  const s = useStudio();
  const t = useT();
  const styles = useStyles();
  const { project, doc } = s;
  const productName = useProductName();
  const product = productName || t("req.yourProduct");
  const windows = text(doc.get(["requirements", "windows"]));
  const arch = text(doc.get(["requirements", "architecture"]));
  const memory = Number(text(doc.get(["requirements", "memoryMb"])));
  const admin = doc.get(["requirements", "admin"]) === true;
  const custom = useItemsAt(["requirements", "custom"]);
  const winName = WINDOWS_NAMES.find((w) => w.value === windows)?.name ?? (windows ? t("req.windowsVersion", { version: windows }) : "");
  return (
    <>
      <Section title={t("req.title")} description={t("req.intro")}>
        <div className={styles.stack}>
          <SelectField path={["requirements", "windows"]} label={t("req.windows")} helpKey="help.req.windows" options={WINDOWS_NAMES.map((w) => ({ value: w.value, label: t("req.orLater", { name: w.name }) }))} emptyLabel={t("req.anyWindows")} />
          {windows !== "" && <Preview message={t("req.msgWindows", { product, name: winName })} />}
        </div>
        <div className={styles.stack}>
          <SelectField
            path={["requirements", "architecture"]}
            label={t("req.architecture")}
            helpKey="help.req.architecture"
            options={[{ value: "x64", label: t("req.archX64") }, { value: "arm64", label: t("req.archArm64") }, { value: "x86", label: t("req.archX86") }]}
            emptyLabel={t("req.anyArch")}
          />
          {arch !== "" && <Preview message={t(arch === "x64" ? "req.msgX64" : arch === "arm64" ? "req.msgArm64" : "req.msgX86", { product })} />}
        </div>
        <div className={styles.stack}>
          <BoolField path={["requirements", "admin"]} label={t("req.admin")} helpKey="help.req.admin" />
          {admin && <Preview message={t("req.msgAdmin", { product })} />}
        </div>
        <div className={styles.stack}>
          <SelectField path={["requirements", "memoryMb"]} label={t("req.memory")} helpKey="help.req.memory" options={MEMORY_MB.map((m) => ({ value: String(m), label: t("req.gb", { gb: m / 1024 }) }))} emptyLabel={t("req.anyMemory")} />
          {memory > 0 && <Preview message={t("req.msgMemory", { product, mb: memory })} />}
        </div>
      </Section>
      <ListSection
        section="requirements"
        path={["requirements", "installed"]}
        title={t("req.installedTitle")}
        note={t("req.installedNote")}
        emptyText={t("req.installedEmpty")}
        addLabel={t("req.installedAdd")}
        newItem={() => ({ name: t("req.newName"), registry: "" })}
        cardTitle={(it, i) => text(it.name) || t("req.installedCard", { n: i + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(it, i) => <InstalledBody item={it} index={i} productName={product} />}
      </ListSection>
      <Advanced forceOpen={custom.length > 0}>
        <ListSection
          section="requirements"
          path={["requirements", "custom"]}
          title={t("req.customTitle")}
          note={t("req.customNote")}
          emptyText={t("req.customEmpty")}
          addLabel={t("req.customAdd")}
          newItem={() => ({ condition: "" })}
          cardTitle={(it, i) => text(it.condition) || t("req.customCard", { n: i + 1 })}
          removeLabel={(name) => t("system.remove", { name })}
        >
          {(it, i) => (
            <>
              <TextField path={["requirements", "custom", i, "condition"]} label={t("req.condition")} helpKey="help.req.condition" ltr required placeholder="VersionNT64 AND NOT MsiNTProductType=1" />
              <TextField path={["requirements", "custom", i, "message"]} label={t("req.ownMessage")} helpKey="help.req.message" />
              <Preview message={text(it.message) || t("req.msgCustom", { product })} />
            </>
          )}
        </ListSection>
      </Advanced>
    </>
  );
}
