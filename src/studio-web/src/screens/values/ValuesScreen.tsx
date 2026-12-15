import { Button, Input, makeStyles, tokens } from "@fluentui/react-components";
import { Add16Regular, Copy16Regular, Document16Regular, DocumentText16Regular, Image16Regular, Window16Regular } from "@fluentui/react-icons";
import { useMemo } from "react";
import { pathKey, useDraft } from "../../components/fields";
import { EmptyState } from "../../components/EmptyState";
import { DeleteNamed } from "../../components/DeleteNamed";
import { IconButton } from "../../components/IconButton";
import { Only, Screen, Section } from "../../components/layout";
import { ValueInput } from "../../components/ValueInput";
import type { StringKey } from "../../i18n";
import { useStore, useStudio, useT } from "../../state/context";
import { countRefs } from "../../state/refEdits";
import { assetType } from "../../state/references";
import { space, typeScale } from "../../theme/tokens";
import { isObj, text, useCommitDraft } from "../system/parts";
import { normSource } from "../autoDetect";
import { useImage } from "../content/useImage";
import { NameBox } from "./NameBox";

export const useRowStyles = makeStyles({
  list: { listStyle: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column" },
  row: {
    display: "grid",
    gridTemplateColumns: "minmax(140px, 1fr) minmax(220px, 2fr) auto",
    columnGap: space.s4,
    rowGap: space.s1,
    alignItems: "start",
    paddingBlock: space.s3,
    borderBlockEndWidth: "1px",
    borderBlockEndStyle: "solid",
    borderBlockEndColor: tokens.colorNeutralStroke2,
    "@media (max-width: 760px)": { gridTemplateColumns: "minmax(0, 1fr) auto" },
  },
  head: { color: tokens.colorNeutralForeground3, ...typeScale.caption, paddingBlock: space.s1 },
  headRow: {
    display: "grid",
    gridTemplateColumns: "minmax(140px, 1fr) minmax(220px, 2fr) auto",
    columnGap: space.s4,
    borderBlockEndWidth: "1px",
    borderBlockEndStyle: "solid",
    borderBlockEndColor: tokens.colorNeutralStroke2,
    "@media (max-width: 760px)": { display: "none" },
  },
  headSpacer: { width: "64px" },
  cell: { display: "flex", flexDirection: "column", gap: space.s1, minWidth: 0 },
  actions: { display: "flex", alignItems: "center", gap: space.s1 },
  meta: { margin: 0, color: tokens.colorNeutralForeground3, ...typeScale.caption },
  code: { fontFamily: "var(--installo-font-mono, Consolas, monospace)", direction: "ltr", unicodeBidi: "isolate" },
  warn: { margin: 0, color: tokens.colorPaletteDarkOrangeForeground1, ...typeScale.caption, gridColumn: "1 / -1" },
  toolbar: { display: "flex", gap: space.s2, alignItems: "center" },
  thumb: { width: "32px", height: "32px", objectFit: "contain", borderRadius: tokens.borderRadiusSmall, backgroundColor: tokens.colorNeutralBackground3, flexShrink: 0 },
  typeBox: { width: "32px", height: "32px", display: "flex", alignItems: "center", justifyContent: "center", color: tokens.colorNeutralForeground3, backgroundColor: tokens.colorNeutralBackground3, borderRadius: tokens.borderRadiusSmall, flexShrink: 0 },
  assetFile: { display: "flex", gap: space.s3, alignItems: "flex-start", minWidth: 0 },
  assetFileInput: { flexGrow: 1, minWidth: 0 },
});

const SECRET_LOOKING = /(PASSWORD|PASSWD|SECRET|TOKEN|PRIVATE|API_?KEY)/i;

/** The column names above a list of rows (the rows themselves are named groups, so this is for sighted users only). */
function ColumnHeads({ first, second }: { first: string; second: string }) {
  const styles = useRowStyles();
  return (
    <div className={styles.headRow} aria-hidden="true">
      <span className={styles.head}>{first}</span>
      <span className={styles.head}>{second}</span>
      <span className={styles.headSpacer} />
    </div>
  );
}

/** "Used 3 times" for a count. */
export function usedText(t: ReturnType<typeof useT>, count: number): string {
  return count === 0 ? t("vals.used.none") : count === 1 ? t("vals.used.one") : t("vals.used.many", { count });
}

/** A unique key for a new entry: `base`, then `base2`, `base3`. */
export function uniqueKey(base: string, taken: readonly string[]): string {
  const clean = base.replace(/[^A-Za-z0-9_.-]+/g, "_").replace(/^[^A-Za-z_]+/, "") || "item";
  let name = clean;
  for (let n = 2; taken.includes(name); n++) name = `${clean}${n}`;
  return name;
}

function copyRef(ref: string): void {
  void navigator.clipboard?.writeText(ref).catch(() => undefined);
}

function VariableRow({ name, siblings, used }: { name: string; siblings: string[]; used: number }) {
  const t = useT();
  const store = useStore();
  const styles = useRowStyles();
  const path = ["variables", name] as const;
  const d = useDraft(path, false);
  const ref = "${" + name + "}";
  const secret = d.draft !== "" && SECRET_LOOKING.test(name) && !d.draft.includes("${env:");
  return (
    <li>
      <div className={styles.row} role="group" aria-label={t("vals.var.row", { name })}>
      <div className={styles.cell}>
        <NameBox section="variables" name={name} siblings={siblings} label={`${t("var.name")}: ${name}`} />
        <p className={styles.meta}>
          {usedText(t, used)}
        </p>
      </div>
      <div className={styles.cell} data-path={pathKey(path)} onFocus={() => store.setActivePath([...path])}>
        <ValueInput value={d.draft} onChange={d.onChange} onBlur={d.onBlur} type="text" ltr label={`${t("var.value")}: ${name}`} />
        {d.message && <p className={styles.warn} role="alert">{d.message}</p>}
      </div>
      <div className={styles.actions}>
        <IconButton label={t("vals.copyRef", { ref })} icon={<Copy16Regular />} onClick={() => copyRef(ref)} />
        <DeleteNamed section="variables" name={name} uses={used} label={t("system.remove", { name })} />
      </div>
      {secret && (
        <p className={styles.warn} role="status">
          {t("var.secret")}
        </p>
      )}
      </div>
    </li>
  );
}

function VariablesSection() {
  const t = useT();
  const store = useStore();
  const styles = useRowStyles();
  const s = useStudio();
  const raw = s.doc.get(["variables"]);
  const names = isObj(raw) ? Object.keys(raw) : [];
  const add = () =>
    store.edit((d) => {
      const now = d.get(["variables"]);
      const name = uniqueKey("NAME", isObj(now) ? Object.keys(now) : []);
      return isObj(now) && Object.keys(now).length > 0 ? d.insertKey(["variables"], name, "") : d.set(["variables"], { [name]: "" });
    });
  return (
    <Section title={t("var.section")} description={t("var.intro")}>
      {names.length === 0 && <EmptyState text={t("var.empty")} />}
      <div className={styles.toolbar}>
        <Button icon={<Add16Regular />} onClick={add}>
          {t("var.add")}
        </Button>
      </div>
      {names.length > 0 && (
        <>
        <ColumnHeads first={t("var.name")} second={t("var.value")} />
        <ul className={styles.list} aria-label={t("var.section")}>
          {names.map((n) => (
            <VariableRow key={n} name={n} siblings={names.filter((x) => x !== n)} used={countRefs(s.text, "variables", n)} />
          ))}
        </ul>
        </>
      )}
    </Section>
  );
}

const TYPE_LABEL: Record<string, StringKey> = { icon: "vals.asset.type.icon", image: "vals.asset.type.image", text: "vals.asset.type.text", other: "vals.asset.type.other" };

/** The small picture of an asset: the image itself for icons and images, else an icon by file type. */
function AssetThumb({ name, file, kind }: { name: string; file: string; kind: string }) {
  const t = useT();
  const styles = useRowStyles();
  const showImage = kind === "icon" || kind === "image";
  const url = useImage(showImage && !file.includes("${") ? file : undefined);
  if (url) return <img className={styles.thumb} src={url} alt={t("vals.asset.preview", { name })} />;
  const ext = /\.[^./\\]+$/.exec(file.toLowerCase())?.[0];
  const Icon = showImage ? Image16Regular : kind === "text" ? DocumentText16Regular : ext === ".exe" || ext === ".dll" ? Window16Regular : Document16Regular;
  return (
    <span className={styles.typeBox} title={t(TYPE_LABEL[kind] ?? "vals.asset.type.other")} aria-hidden="true">
      <Icon />
    </span>
  );
}

function AssetRow({ name, siblings, used }: { name: string; siblings: string[]; used: number }) {
  const t = useT();
  const store = useStore();
  const styles = useRowStyles();
  const { doc } = useStudio();
  const value = doc.get(["assets", name]);
  const asMap = isObj(value);
  const filePath = asMap ? (["assets", name, "path"] as const) : (["assets", name] as const);
  const d = useDraft(filePath, false);
  const description = asMap ? text(value.description) : "";
  const ref = "${asset:" + name + "}";
  const kind = assetType(d.draft);
  const desc = useCommitDraft(description, (v) => {
    const next = v.trim();
    store.edit((x) => {
      const cur = x.get(["assets", name]);
      const path = isObj(cur) ? text(cur.path) : text(cur);
      if (next === "") return isObj(cur) ? (text(cur.description) === "" ? [] : x.replace(["assets", name], path)) : [];
      return x.replace(["assets", name], { path, description: next });
    });
  });
  const browse = () =>
    store.client.pickFiles("file", false).then((r) => {
      const p = r[0];
      if (p) d.setNow(normSource(p, false));
    });
  return (
    <li>
      <div className={styles.row} role="group" aria-label={t("vals.asset.row", { name })}>
      <div className={styles.cell}>
        <NameBox section="assets" name={name} siblings={siblings} label={`${t("vals.asset.name")}: ${name}`} />
        <p className={styles.meta}>
          {t(TYPE_LABEL[kind] ?? "vals.asset.type.other")} - {usedText(t, used)}
        </p>
      </div>
      <div className={styles.cell}>
        <div className={styles.assetFile}>
          <AssetThumb name={name} file={d.draft} kind={kind} />
          <div className={styles.assetFileInput}>
            <div data-path={pathKey(filePath)} onFocus={() => store.setActivePath([...filePath])}>
              <ValueInput
                value={d.draft}
                onChange={d.onChange}
                onBlur={d.onBlur}
                type="file"
                ltr
                label={`${t("vals.asset.file")}: ${name}`}
                contentAfter={<IconButton label={t("vals.asset.browse")} icon={<Document16Regular />} appearance="transparent" onClick={() => void browse()} />}
              />
            {d.message && <p className={styles.warn} role="alert">{d.message}</p>}
            </div>
          </div>
        </div>
        <Input
          size="small"
          value={desc.draft}
          placeholder={t("vals.asset.description")}
          aria-label={`${t("vals.asset.description")}: ${name}`}
          onChange={(_, data) => desc.onChange(data.value)}
          onBlur={desc.onBlur}
          onKeyDown={(e) => e.key === "Enter" && desc.onBlur()}
        />
      </div>
      <div className={styles.actions}>
        <IconButton label={t("vals.copyRef", { ref })} icon={<Copy16Regular />} onClick={() => copyRef(ref)} />
        <DeleteNamed section="assets" name={name} uses={used} label={t("system.remove", { name })} />
      </div>
      </div>
    </li>
  );
}

function AssetsSection() {
  const t = useT();
  const store = useStore();
  const styles = useRowStyles();
  const s = useStudio();
  const raw = s.doc.get(["assets"]);
  const names = isObj(raw) ? Object.keys(raw) : [];
  const counts = useMemo(() => Object.fromEntries(names.map((n) => [n, countRefs(s.text, "assets", n)])), [s.text, names.join("|")]); // eslint-disable-line react-hooks/exhaustive-deps
  const add = () =>
    store.client.pickFiles("file", false).then((r) => {
      const p = r[0];
      if (!p) return;
      const file = normSource(p, false);
      const base = file.split("/").pop()!.replace(/\.[^.]*$/, "");
      store.edit((d) => {
        const now = d.get(["assets"]);
        const name = uniqueKey(base, isObj(now) ? Object.keys(now) : []);
        return isObj(now) && Object.keys(now).length > 0 ? d.insertKey(["assets"], name, file) : d.set(["assets"], { [name]: file });
      });
    });
  return (
    <Section title={t("vals.assets.title")} description={t("vals.assets.intro")}>
      {names.length === 0 && <EmptyState text={t("vals.assets.empty")} />}
      <div className={styles.toolbar}>
        <Button icon={<Add16Regular />} onClick={() => void add()}>
          {t("vals.assets.add")}
        </Button>
      </div>
      {names.length > 0 && (
        <>
          <ColumnHeads first={t("vals.asset.name")} second={t("vals.asset.file")} />
          <ul className={styles.list} aria-label={t("vals.assets.title")}>
            {names.map((n) => (
              <AssetRow key={n} name={n} siblings={names.filter((x) => x !== n)} used={counts[n] ?? 0} />
            ))}
          </ul>
        </>
      )}
    </Section>
  );
}

/** The page "Variables and assets": named values and named files, with where they are used. */
export function ValuesScreen() {
  const t = useT();
  return (
    <Screen title={t("nav.values")} intro={t("page.values.intro")}>
      <Only keys={["variables"]}>
        <VariablesSection />
      </Only>
      <Only keys={["assets"]}>
        <AssetsSection />
      </Only>
    </Screen>
  );
}
