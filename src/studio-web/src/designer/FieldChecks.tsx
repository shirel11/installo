// The "Checks" section of a field in the properties pane: the same cards as the Install steps page, written as the `checks:` of the field.
// A check added here is checked when Next is clicked on the page that holds the field.
import { Button, makeStyles, tokens } from "@fluentui/react-components";
import { ShieldCheckmark16Regular } from "@fluentui/react-icons";
import { useContext, useMemo, useState } from "react";
import type { StringKey } from "../i18n";
import { useStore, useStudio, useT } from "../state/context";
import { useStepsData } from "../screens/steps/data";
import { addItem, newCheck } from "../screens/steps/edits";
import { KindGallery } from "../screens/steps/Gallery";
import { CheckCard } from "../screens/steps/ItemCards";
import { CHECK_KINDS, getIn, readChecks, type CheckKind, type Path } from "../screens/steps/model";
import type { FieldType } from "../screens/experience/flow";
import { ControllerContext } from "./useController";

const useStyles = makeStyles({
  group: { display: "flex", flexDirection: "column", gap: "12px", minWidth: 0 },
  head: { display: "flex", alignItems: "center", gap: "6px", margin: 0, fontSize: "12px", lineHeight: "16px", fontWeight: 600, color: tokens.colorNeutralForeground2 },
  note: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
  list: { display: "flex", flexDirection: "column", gap: "8px", margin: 0, padding: 0, listStyleType: "none" },
  foot: { display: "flex", gap: "8px", flexWrap: "wrap", alignItems: "center" },
});

/** The kinds worth offering first for a field of this type; the rest follow. */
export function kindsForField(type: FieldType): CheckKind[] {
  const first: CheckKind[] =
    type === "path"
      ? ["folderExists", "contains", "empty", "writable", "freeSpaceMb", "notContains", "fileExists"]
      : type === "port" || type === "number"
        ? ["portFree", "matches", "equals", "notEquals"]
        : type === "url"
          ? ["reachable", "matches"]
          : ["matches", "equals", "notEquals"];
  return [...first, ...CHECK_KINDS.filter((x) => !first.includes(x))];
}

/** Checks of one field. `base` is the address of the field map (`pages.0.blocks.2.field`). */
export function FieldChecks({ base, type }: { base: Path; type: FieldType }) {
  const t = useT();
  const store = useStore();
  const styles = useStyles();
  const data = useStepsData();
  const { project } = useStudio();
  const ctl = useContext(ControllerContext);
  const listPath: Path = useMemo(() => [...base, "checks"], [base]);
  const items = useMemo(() => readChecks(getIn(project.raw, listPath)), [project.raw, listPath]);
  const [open, setOpen] = useState<number | undefined>(undefined);
  const announce = (message: string) => ctl?.announce(message);
  // Only the fields of the custom pages are checked when Next is clicked; the fields of the standard screens have no `checks`.
  if (ctl && ctl.model.screen !== "custom") return null;
  const title = items.length > 0 ? t("steps.field.titleN", { n: items.length }) : t("steps.field.title");
  const k = (key: string): StringKey => key as StringKey;
  const context = data.checkContext(type);
  // The field itself, so every card says in words what it checks.
  const field = data.fields.find((f) => f.path.join(".") === base.join("."));
  const subject = field ? { id: field.id, name: field.label || field.id, page: field.pageTitle, pageId: field.pageId } : undefined;

  return (
    <div className={styles.group} role="group" aria-label={t("steps.field.title")} data-field-checks="">
      <h4 className={styles.head}>
        <ShieldCheckmark16Regular />
        {title}
      </h4>
      <p className={styles.note}>{items.length === 0 ? t("steps.field.empty") : t("steps.field.intro")}</p>
      {items.length > 0 && (
        <ul className={styles.list} aria-label={t("steps.field.title")}>
          {items.map((c, i) => (
            <li key={i}>
              <CheckCard
                check={c}
                listPath={listPath}
                scope="field"
                fieldType={type}
                subject={subject}
                context={context}
                screenOptions={[]}
                scripts={data.scripts}
                onOpenScripts={() => store.navigatePage("values")}
                open={open === i}
                onOpenChange={(o) => setOpen(o ? i : undefined)}
                moveUp={i > 0 ? i - 1 : undefined}
                moveDown={i < items.length - 1 ? i + 1 : undefined}
                onMoved={(index) => setOpen(open === i ? index : open)}
                onRemoved={() => setOpen(undefined)}
                onDuplicated={(index) => setOpen(index)}
                announce={announce}
                seed={data.seed}
                fields={data.fields}
              />
            </li>
          ))}
        </ul>
      )}
      <div className={styles.foot}>
        <KindGallery
          family="check"
          kinds={kindsForField(type)}
          label={t("steps.add.check")}
          title={t("steps.add.checkTitle")}
          dataId="field-check"
          onPick={(kind) => {
            store.edit(addItem(listPath, newCheck(kind as CheckKind, "field", data.seed)));
            setOpen(items.length);
            announce(t("steps.add.announce.check", { name: t(k(`steps.check.${kind}`)) }));
          }}
        />
        <Button size="small" appearance="subtle" onClick={() => store.navigatePage("steps")}>
          {t("steps.field.all")}
        </Button>
      </div>
    </div>
  );
}
