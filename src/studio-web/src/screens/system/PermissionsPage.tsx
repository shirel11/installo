import { Button, Input, Radio, RadioGroup, Select, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { Add16Regular, Delete16Regular, PersonAdd16Regular } from "@fluentui/react-icons";
import { EmptyState } from "../../components/EmptyState";
import { IconButton } from "../../components/IconButton";
import { ItemCard } from "../../components/ItemCard";
import { Advanced, Grid, Screen, Section } from "../../components/layout";
import { TextField, pathKey, useDraft } from "../../components/fields";
import { ValueInput } from "../../components/ValueInput";
import { useStore, useT } from "../../state/context";
import type { StringKey } from "../../i18n";
import { space, typeScale } from "../../theme/tokens";
import { str } from "./kit";
import { useServiceAccounts, useTargetChoices } from "./permissionTargets";
import { useCommitDraft, useItems } from "./parts";
import { TARGET_KINDS, kindOf, levelOf, levelsFor, permissionRows, type Level, type PermRow, type TargetKind } from "./permissionsModel";

const useStyles = makeStyles({
  table: { width: "100%", borderCollapse: "collapse" },
  th: { textAlign: "start", ...typeScale.caption, color: tokens.colorNeutralForeground2, paddingBlock: space.s1, paddingInline: space.s2, whiteSpace: "nowrap" },
  td: { paddingBlock: space.s2, paddingInline: space.s2, verticalAlign: "top", borderTop: `1px solid ${tokens.colorNeutralStroke2}` },
  tdSame: { borderTopStyle: "none", paddingBlockStart: 0 },
  target: { display: "grid", gridTemplateColumns: "minmax(110px, 150px) minmax(160px, 1fr)", gap: space.s2 },
  access: { display: "flex", flexDirection: "row", alignItems: "center", gap: space.s2, flexWrap: "wrap" },
  custom: { ...typeScale.caption, color: tokens.colorNeutralForeground2 },
  acts: { display: "flex", gap: space.s1, justifyContent: "flex-end" },
  wrap: { overflowX: "auto" },
  footer: { display: "flex", gap: space.s2 },
  mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
});

const LEVEL_LABEL: Record<Level, StringKey> = { read: "perm.level.read", modify: "perm.level.modify", full: "perm.level.full", "start-stop": "perm.level.startStop" };
const KIND_LABEL: Record<TargetKind, StringKey> = { path: "perm.targetPath", registry: "perm.targetRegistry", service: "perm.targetService" };

/** Which kind of target a permission item has. Changing it renames the key and keeps its text. */
function KindSelect({ item, kind, label }: { item: number; kind: TargetKind; label: string }) {
  const store = useStore();
  const t = useT();
  return (
    <Select
      size="small"
      aria-label={label}
      value={kind}
      onChange={(_, d) => {
        const next = d.value as TargetKind;
        if (next === kind) return;
        store.edit((doc) => {
          const base = ["permissions", item];
          const ordered = doc.has([...base, kind]) ? doc.renameKey([...base, kind], next) : doc.insertKey(base, next, "");
          // A service permission cannot hold read or modify: the account keeps its level only when it fits.
          return ordered;
        });
      }}
    >
      {TARGET_KINDS.map((k) => (
        <option key={k} value={k}>
          {t(KIND_LABEL[k])}
        </option>
      ))}
    </Select>
  );
}

/** The account name of a row: editing it renames the key of the grant map. */
function AccountCell({ row, taken, label }: { row: PermRow; taken: string[]; label: string }) {
  const store = useStore();
  const t = useT();
  const d = useCommitDraft(row.account, (value) => {
    const next = value.trim();
    if (next === "" || next === row.account || taken.includes(next)) return;
    store.edit((doc) => (row.account === "" ? doc.insertKey(["permissions", row.item], "grant", { [next]: "read" }) : doc.renameKey(["permissions", row.item, "grant", row.account], next)));
  });
  const accounts = useServiceAccounts();
  const bad = d.draft.trim() !== "" && d.draft.trim() !== row.account && taken.includes(d.draft.trim()) ? t("map.nameTaken") : undefined;
  return (
    <div data-path={pathKey(["permissions", row.item, "grant", row.account])} onKeyDown={(e) => e.key === "Enter" && d.onBlur()}>
      <ValueInput type="account" label={label} ltr value={d.draft} onChange={d.onChange} onBlur={d.onBlur} choices={accounts} aria-invalid={bad ? true : undefined} />
      {bad && <span className="sr-only" role="alert">{bad}</span>}
    </div>
  );
}

/** The target of a permission: a folder, a registry key or a service, chosen from what the product has or typed. */
function TargetCell({ item, kind, label }: { item: number; kind: TargetKind; label: string }) {
  const store = useStore();
  const path = ["permissions", item, kind] as const;
  const d = useDraft(path, false);
  const choices = useTargetChoices(kind);
  return (
    <div data-path={pathKey(path)} onFocus={() => store.setActivePath([...path])} onKeyDown={(e) => e.key === "Enter" && d.onBlur()}>
      <ValueInput type={kind === "service" ? "service" : "path"} label={label} ltr value={d.draft} onChange={d.onChange} onBlur={d.onBlur} choices={choices} choicesOnly replace aria-invalid={d.message ? true : undefined} />
    </div>
  );
}

/** Read, Modify or Full control for one account of one target. A detailed right stays as it is until a level is chosen. */
function AccessCell({ row, name }: { row: PermRow; name: string }) {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const level = levelOf(row.value);
  const custom = row.value !== undefined && level === undefined ? (Array.isArray(row.value) ? row.value.map(str).join(", ") : str(row.value)) : undefined;
  const levels = levelsFor(row.kind);
  return (
    <div className={styles.access}>
      <RadioGroup
        layout="horizontal"
        aria-label={t("perm.accessOf", { name })}
        value={level && levels.includes(level) ? level : ""}
        onChange={(_, d) => {
          if (row.account === "") return;
          store.edit((doc) => doc.replace(["permissions", row.item, "grant", row.account], d.value));
        }}
      >
        {levels.map((l) => (
          <Radio key={l} value={l} label={t(LEVEL_LABEL[l])} />
        ))}
      </RadioGroup>
      {custom !== undefined && <span className={styles.custom}>{t("perm.custom", { rights: custom })}</span>}
    </div>
  );
}

/** Detailed rights per account, for the cases the three simple levels do not cover. Empty means the simple level above applies. */
function CustomRightsRow({ row }: { row: PermRow }) {
  const store = useStore();
  const t = useT();
  const external = Array.isArray(row.value) ? row.value.map(str).join(", ") : str(row.value);
  const d = useCommitDraft(external, (value) => {
    const parts = value.split(",").map((x) => x.trim()).filter((x) => x !== "");
    if (parts.length === 0) return;
    store.edit((doc) => doc.replace(["permissions", row.item, "grant", row.account], parts.length === 1 ? parts[0]! : parts));
  });
  const name = `${row.target}: ${row.account}`;
  return (
    <tr>
      <td className="mono">{name}</td>
      <td>
        <Input size="small" dir="ltr" value={d.draft} aria-label={t("perm.rightsOf", { name })} onChange={(_, data) => d.onChange(data.value)} onBlur={d.onBlur} onKeyDown={(e) => e.key === "Enter" && d.onBlur()} />
      </td>
    </tr>
  );
}

function CustomRights({ rows }: { rows: PermRow[] }) {
  const t = useT();
  const withAccount = rows.filter((r) => r.account !== "");
  if (withAccount.length === 0) return null;
  return (
    <Section title={t("perm.rights.section")} description={t("perm.rights.note")}>
      <table aria-label={t("perm.rights.section")}>
        <tbody>
          {withAccount.map((r) => (
            <CustomRightsRow key={`${r.item}.${r.account}`} row={r} />
          ))}
        </tbody>
      </table>
    </Section>
  );
}

/** Who may do what to a folder, a registry key or a service after the install: one row per account. */
export function PermissionsPage() {
  const t = useT();
  const store = useStore();
  const styles = useStyles();
  const items = useItems("permissions");
  const rows = permissionRows(items);
  const sddlItems = items.map((it, i) => ({ it, i })).filter(({ it }) => "sddl" in it);

  const addPermission = () => store.edit((d) => d.insertItem(["permissions"], { path: "", grant: { Users: "read" } }));
  const addAccount = (item: number, existing: string[]) =>
    store.edit((d) => {
      let name = "Users";
      for (let n = 2; existing.includes(name); n++) name = `Users${n}`;
      return d.has(["permissions", item, "grant"]) ? d.insertKey(["permissions", item, "grant"], name, "read") : d.insertKey(["permissions", item], "grant", { [name]: "read" });
    });
  const removeRow = (row: PermRow, count: number) =>
    store.edit((d) => (count <= 1 || row.account === "" ? d.removeItem(["permissions"], row.item) : d.remove(["permissions", row.item, "grant", row.account])));

  return (
    <Screen title={t("nav.permissions")} intro={t("page.permissions.intro")}>
      <Section title={t("perm.section")}>
        {rows.length === 0 ? (
          <EmptyState text={t("perm.empty")} action={<Button icon={<Add16Regular />} onClick={addPermission}>{t("perm.add")}</Button>} />
        ) : (
          <>
            <div className={styles.wrap}>
              <table className={styles.table} aria-label={t("perm.section")}>
                <thead>
                  <tr>
                    <th scope="col" className={styles.th}>{t("perm.target")}</th>
                    <th scope="col" className={styles.th}>{t("perm.account")}</th>
                    <th scope="col" className={styles.th}>{t("perm.access")}</th>
                    <th scope="col" className={styles.th}><span className="sr-only">{t("common.remove")}</span></th>
                  </tr>
                </thead>
                <tbody>
                  {rows.map((row) => {
                    const siblings = rows.filter((r) => r.item === row.item);
                    const name = `${row.target || t("perm.card", { n: row.item + 1 })}: ${row.account || "?"}`;
                    return (
                      <tr key={`${row.item}.${row.account}`} aria-label={name}>
                        <td className={mergeClasses(styles.td, !row.first && styles.tdSame)}>
                          {row.first && (
                            <div className={styles.target}>
                              <KindSelect item={row.item} kind={row.kind} label={t("perm.targetOf", { name: row.target || String(row.item + 1) })} />
                              <TargetCell item={row.item} kind={row.kind} label={t(`perm.${row.kind}` as const)} />
                            </div>
                          )}
                        </td>
                        <td className={styles.td}>
                          <AccountCell row={row} taken={siblings.map((r) => r.account).filter((a) => a !== row.account)} label={t("perm.accountOf", { name: row.target || String(row.item + 1) })} />
                        </td>
                        <td className={styles.td}>
                          <AccessCell row={row} name={name} />
                        </td>
                        <td className={styles.td}>
                          <div className={styles.acts}>
                            {row.first && <IconButton label={t("perm.grantAdd")} icon={<PersonAdd16Regular />} onClick={() => addAccount(row.item, siblings.map((r) => r.account))} />}
                            <IconButton label={t("system.remove", { name })} icon={<Delete16Regular />} onClick={() => removeRow(row, siblings.length)} />
                          </div>
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
            <div className={styles.footer}>
              <Button icon={<Add16Regular />} onClick={addPermission}>{t("perm.add")}</Button>
            </div>
          </>
        )}
      </Section>
      <Advanced id="permissions">
        <CustomRights rows={rows} />
        <Section title={t("perm.sddl.section")} description={t("perm.sddlNote")}>
          {sddlItems.map(({ it, i }) => {
            const kind = kindOf(it);
            return (
              <ItemCard key={i} title={str(it[kind]) || t("perm.card", { n: i + 1 })} ltrTitle collapsible={false} actions={[{ id: "remove", label: t("system.remove", { name: str(it[kind]) || t("perm.card", { n: i + 1 }) }), icon: <Delete16Regular />, onClick: () => store.edit((d) => d.removeItem(["permissions"], i)) }]}>
                <Grid>
                  <TextField path={["permissions", i, kind]} label={t(`perm.${kind}` as const)} helpKey={`help.permissions.${kind}` as const} ltr required />
                </Grid>
                <TextField path={["permissions", i, "sddl"]} label={t("perm.sddl")} helpKey="help.permissions.sddl" ltr multiline />
              </ItemCard>
            );
          })}
          <div className={styles.footer}>
            <Button icon={<Add16Regular />} onClick={() => store.edit((d) => d.insertItem(["permissions"], { path: "", sddl: "" }))}>{t("perm.sddl.add")}</Button>
          </div>
        </Section>
      </Advanced>
    </Screen>
  );
}
