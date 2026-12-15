import { Button, Dialog, DialogActions, DialogBody, DialogContent, DialogSurface, DialogTitle, makeStyles, tokens } from "@fluentui/react-components";
import { Add16Regular, Delete16Regular, TextIndentDecrease16Regular, TextIndentIncrease16Regular } from "@fluentui/react-icons";
import { useState } from "react";
import { BoolField } from "../system/parts";
import { TextField } from "../../components/fields";
import { ItemCard, ItemList, moveActions, type ItemAction } from "../../components/ItemCard";
import { Advanced, Section } from "../../components/layout";
import { useStore, useStudio, useT } from "../../state/context";
import { space, typeScale } from "../../theme/tokens";
import { addPart, canIndent, canOutdent, deletePart, fallbackPart, flattenParts, indentPart, outdentPart, partName, readParts, usageByPart, usageTotal, type PartNode, type Usage } from "./optionalParts";

const useStyles = makeStyles({
  note: { margin: 0, ...typeScale.body, color: tokens.colorNeutralForeground2, maxWidth: "70ch" },
  linkRow: { display: "flex", alignItems: "center", gap: space.s2, flexWrap: "wrap" },
  d0: {},
  d1: { paddingInlineStart: space.s5 },
  d2: { paddingInlineStart: space.s7 },
  d3: { paddingInlineStart: "72px" },
  mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)", ...typeScale.caption, color: tokens.colorNeutralForeground2 },
  main: { margin: 0, ...typeScale.caption, color: tokens.colorNeutralForeground2 },
});
const DEPTH = ["d0", "d1", "d2", "d3"] as const;

/** "2 file rules, 1 shortcut". */
function usageWhat(t: ReturnType<typeof useT>, u: Usage | undefined): string {
  const bits: string[] = [];
  if (u?.files) bits.push(t(u.files === 1 ? "parts.useFile" : "parts.useFiles", { count: u.files }));
  if (u?.shortcuts) bits.push(t(u.shortcuts === 1 ? "parts.useShortcut" : "parts.useShortcuts", { count: u.shortcuts }));
  if (u?.other) bits.push(t(u.other === 1 ? "parts.useOther" : "parts.useOthers", { count: u.other }));
  return bits.join(", ");
}

/** "Used by 2 file rules, 1 shortcut" or "Nothing uses it yet". */
function usageText(t: ReturnType<typeof useT>, u: Usage | undefined): string {
  const what = usageWhat(t, u);
  return what === "" ? t("parts.useNone") : t("parts.usedBy", { what });
}

/** The tree editor for `features`, shown to the user as optional parts. */
export function PartsEditor() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const roots = readParts(s.project.raw);
  const all = flattenParts(roots);
  const usage = usageByPart(s.project.raw);
  const [added, setAdded] = useState<string | undefined>();
  const [pending, setPending] = useState<PartNode | undefined>();

  const add = (parent?: PartNode) => {
    const name = t("parts.newName");
    store.edit((d) => addPart(d, roots, name, parent));
    setAdded(name);
  };
  const remove = (p: PartNode) => {
    const owned = flattenParts([p]).reduce((n, x) => n + usageTotal(usage.get(x.id)), 0);
    if (owned > 0) setPending(p);
    else store.edit((d) => deletePart(d, roots, p, undefined));
  };

  const actions = (p: PartNode, i: number): ItemAction[] => {
    const name = partName(p);
    const siblings = p.depth === 0 ? roots : (all.find((x) => x.id === p.parentId)?.children ?? []);
    const list = p.path.slice(0, -1);
    const isMain = p.depth === 0 && i === 0 && roots.length > 1;
    return [
      { id: "outdent", label: t("parts.outdent", { name }), icon: <TextIndentDecrease16Regular className="mirror" />, disabled: !canOutdent(p), onClick: () => store.edit((d) => outdentPart(d, roots, p)) },
      { id: "indent", label: t("parts.indent", { name }), icon: <TextIndentIncrease16Regular className="mirror" />, disabled: !canIndent(roots, p), onClick: () => store.edit((d) => indentPart(d, roots, p)) },
      { id: "remove", label: t("parts.remove", { name }), icon: <Delete16Regular />, disabled: isMain, onClick: () => remove(p) },
      { id: "addChild", label: t("parts.addInside", { name }), icon: <Add16Regular />, menu: true, disabled: p.depth >= 3, onClick: () => add(p) },
      ...moveActions(siblings.indexOf(p), siblings.length, (from, to) => store.edit((d) => d.moveItem(list, from, to)), t, name).map((a) => ({ ...a, disabled: a.disabled || (p.depth === 0 && (siblings.indexOf(p) === 0 || (a.id === "up" && siblings.indexOf(p) === 1))) })),
    ];
  };

  const target = pending ? fallbackPart(roots, pending) : undefined;
  const mainId = roots[0]?.id;

  return (
    <>
      <Section title={t("parts.title")} description={t("parts.how")}>
        <div className={styles.linkRow}>
          <p className={styles.note}>{t("parts.screenNote")}</p>
          <Button appearance="transparent" size="small" onClick={() => store.navigatePage("experience")}>
            {t("parts.openScreens")}
          </Button>
        </div>
        <ItemList label={t("parts.title")} addLabel={t("parts.add")} onAdd={() => add()} empty={t("parts.empty")}>
          {all.map((p, i) => {
            const u = usage.get(p.id);
            const title = partName(p);
            const isMain = p.depth === 0 && p.path[1] === 0 && roots.length > 0;
            return (
              <div key={p.id + p.path.join(".")} className={styles[DEPTH[Math.min(p.depth, 3)]!]}>
                <ItemCard
                  title={title}
                  summary={isMain ? t("parts.mainSummary") : [p.required ? t("parts.required") : p.default ? t("parts.onByDefault") : t("parts.offByDefault"), usageText(t, u)].join(" - ")}
                  actions={actions(p, i)}
                  defaultExpanded={added !== undefined && p.title === added && p.id !== mainId}
                >
                  <TextField path={[...p.path, "title"]} label={t("parts.name")} helpKey="help.parts.name" required />
                  <TextField path={[...p.path, "description"]} label={t("parts.description")} helpKey="help.parts.description" multiline />
                  {isMain ? (
                    <p className={styles.main}>{t("parts.mainNote")}</p>
                  ) : (
                    <>
                      <BoolField path={[...p.path, "default"]} label={t("parts.default")} helpKey="help.parts.default" defaultValue />
                      <BoolField path={[...p.path, "required"]} label={t("parts.requiredBox")} helpKey="help.parts.required" />
                    </>
                  )}
                  <Advanced>
                    <BoolField path={[...p.path, "hidden"]} label={t("parts.hidden")} helpKey="help.parts.hidden" />
                    <span className={styles.mono}>{t("parts.idLabel", { id: p.id })}</span>
                  </Advanced>
                </ItemCard>
              </div>
            );
          })}
        </ItemList>
      </Section>
      <Dialog open={!!pending} onOpenChange={(_, v) => !v.open && setPending(undefined)}>
        <DialogSurface>
          <DialogBody>
            <DialogTitle>{t("parts.deleteTitle", { name: pending ? partName(pending) : "" })}</DialogTitle>
            <DialogContent>
              <p>{t("parts.deleteBody", { what: usageWhat(t, pending ? mergeUsage(flattenParts([pending]).map((x) => usage.get(x.id))) : undefined), target: target ? partName(target) : t("parts.mainDefault") })}</p>
            </DialogContent>
            <DialogActions>
              <Button appearance="secondary" onClick={() => setPending(undefined)}>{t("common.cancel")}</Button>
              <Button
                appearance="primary"
                onClick={() => {
                  const p = pending!;
                  setPending(undefined);
                  store.edit((d) => deletePart(d, roots, p, target));
                }}
              >
                {t("parts.deleteMove", { target: target ? partName(target) : t("parts.mainDefault") })}
              </Button>
            </DialogActions>
          </DialogBody>
        </DialogSurface>
      </Dialog>
    </>
  );
}

function mergeUsage(list: Array<Usage | undefined>): Usage {
  return list.reduce<Usage>((a, u) => ({ files: a.files + (u?.files ?? 0), shortcuts: a.shortcuts + (u?.shortcuts ?? 0), other: a.other + (u?.other ?? 0) }), { files: 0, shortcuts: 0, other: 0 });
}
