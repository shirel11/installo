import { Button, Checkbox, Input, Switch, makeStyles, tokens } from "@fluentui/react-components";
import { Add16Regular, ArrowLeft16Regular, ArrowRight16Regular, Copy16Regular, Delete16Regular, LockClosed16Regular, Subtract16Regular } from "@fluentui/react-icons";
import { createContext, useContext, useEffect, useState, type ReactNode } from "react";
import { AdvancedSection } from "../components";
import { FieldShell, HelpButton, SelectField, TextField } from "../components/fields";
import { str } from "../doc/model";
import { useStore, useStudio, useT } from "../state/context";
import type { StringKey } from "../i18n";
import { ACTION_RUNS, HIDEABLE, SCREEN_CARD, freeParts, isHeroPart, IMAGE_ALIGNS, SPACER_SIZES, TEXT_STYLES, isRequiredPart, type BlockNode } from "../screens/experience/blocks";
import { FIELD_TYPES, type PageFieldModel } from "../screens/experience/flow";
import { resetButtons } from "../screens/experience/buttonEdits";
import { ButtonProperties } from "./ButtonProperties";
import { BuiltinProperties } from "./BuiltinProperties";
import { LaunchProgramField } from "./LaunchFields";
import { Outline } from "./Outline";
import { LangField } from "./LangField";
import { MoveMenu } from "./MoveMenu";
import { isolateRuns } from "./replica";
import { PartProperties } from "./PartProperties";
import { PropertyNameField } from "./PropertyNameField";
import { CollapseButton } from "./Toolbox";
import { iconOfNode } from "./names";
import { useController } from "./useController";

/** What the screen strip lets the properties pane do with a custom page. */
export interface PageActions {
  index: number;
  count: number;
  move(to: number): void;
  remove(): void;
}
export const PageActionsContext = createContext<PageActions | null>(null);

const useStyles = makeStyles({
  // The pane scrolls inside the workspace; the page does not.
  root: { display: "flex", flexDirection: "column", gap: "16px", minWidth: 0, minHeight: 0, overflowY: "auto", overflowX: "hidden", paddingInlineEnd: "4px", paddingBlockEnd: "4px" },
  collapse: { display: "flex", justifyContent: "flex-end", marginBlockEnd: "-8px" },
  rail: { display: "flex", flexDirection: "column", alignItems: "center", gap: "2px", minWidth: 0 },
  head: { display: "flex", flexDirection: "column", gap: "2px" },
  title: { margin: 0, display: "flex", alignItems: "center", gap: "6px", fontSize: "16px", lineHeight: "24px", fontWeight: 600 },
  sub: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground3 },
  group: { display: "flex", flexDirection: "column", gap: "12px", minWidth: 0 },
  groupHead: { margin: 0, fontSize: "12px", lineHeight: "16px", fontWeight: 600, color: tokens.colorNeutralForeground2 },
  note: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
  lock: { display: "flex", gap: "6px", alignItems: "flex-start", margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
  row: { display: "flex", gap: "8px", flexWrap: "wrap", alignItems: "center" },
  toggle: { display: "flex", alignItems: "center", justifyContent: "space-between", gap: "8px" },
  footer: { display: "flex", gap: "8px", flexWrap: "wrap", paddingBlockStart: "12px", borderBlockStartWidth: "1px", borderBlockStartStyle: "solid", borderBlockStartColor: tokens.colorNeutralStroke2 },
});

function Group({ title, children }: { title: string; children: ReactNode }) {
  const styles = useStyles();
  return (
    <div className={styles.group} role="group" aria-label={title}>
      <h4 className={styles.groupHead}>{title}</h4>
      {children}
    </div>
  );
}

/** A check box with the "?" that explains it. */
function Toggle({ path, label, checked, helpKey, onChange }: { path: (string | number)[]; label: string; checked: boolean; helpKey: StringKey; onChange: (v: boolean) => void }) {
  const styles = useStyles();
  return (
    <div className={styles.toggle}>
      <Checkbox label={label} checked={checked} onChange={(_, d) => onChange(d.checked === true)} />
      <HelpButton path={path} helpKey={helpKey} />
    </div>
  );
}

/** Choices of a `choice` field, typed as a comma separated list and stored as a YAML list. */
function OptionsField({ path, value, label }: { path: (string | number)[]; value: string[]; label: string }) {
  const store = useStore();
  const external = value.join(", ");
  const [draft, setDraft] = useState(external);
  useEffect(() => setDraft(external), [external]);
  const commit = () => {
    const list = draft.split(",").map((x) => x.trim()).filter((x) => x !== "");
    if (list.join(", ") === external) return;
    store.edit((d) => (list.length === 0 ? (d.has(path) ? d.remove(path) : []) : d.set(path, list)));
  };
  return (
    <FieldShell path={path} label={label} helpKey="designer.help.options">
      <Input value={draft} onChange={(_, d) => setDraft(d.value)} onBlur={commit} onKeyDown={(e) => e.key === "Enter" && commit()} />
    </FieldShell>
  );
}

/** Pixel height of an image block, stored as a number. */
function HeightField({ path, label }: { path: (string | number)[]; label: string }) {
  const store = useStore();
  const { doc } = useStudio();
  const v = doc.get(path);
  const external = typeof v === "number" || typeof v === "string" ? String(v) : "";
  const [draft, setDraft] = useState(external);
  useEffect(() => setDraft(external), [external]);
  const commit = () => {
    const n = Number(draft);
    if (draft.trim() === "") return store.setField(path, "", { removeWhenEmpty: true });
    if (Number.isInteger(n) && n !== v) store.setField(path, n);
  };
  return (
    <FieldShell path={path} label={label} helpKey="designer.help.height">
      <Input type="number" min={16} max={400} value={draft} onChange={(_, d) => setDraft(d.value)} onBlur={commit} onKeyDown={(e) => e.key === "Enter" && commit()} />
    </FieldShell>
  );
}

function FieldProps({ base, f }: { base: (string | number)[]; f: PageFieldModel }) {
  const t = useT();
  const store = useStore();
  const numeric = f.type === "number" || f.type === "port";
  return (
    <>
      <Group title={t("designer.props.content")}>
        <LangField path={[...base, "label"]} label={t("experience.field.label")} helpKey="designer.help.fieldLabel" />
        <SelectField path={[...base, "type"]} label={t("experience.field.type")} helpKey="designer.help.fieldType" emptyLabel={t("experience.type.text")} options={FIELD_TYPES.map((x) => ({ value: x, label: t(`experience.type.${x}`) }))} />
        {f.type === "choice" && <OptionsField path={[...base, "options"]} value={f.options} label={t("experience.field.options")} />}
        {f.type === "checkbox" ? (
          <Toggle path={[...base, "default"]} label={t("experience.field.checked")} checked={f.defaultValue === true} helpKey="designer.help.checked" onChange={(v) => store.setField([...base, "default"], v ? true : "", { removeWhenEmpty: true })} />
        ) : (
          f.type !== "password" && <TextField path={[...base, "default"]} label={t("experience.field.default")} helpKey="designer.help.default" refType="text" />
        )}
        {f.type !== "checkbox" && <LangField path={[...base, "hint"]} label={t("designer.props.hint")} helpKey="designer.help.hint" />}
      </Group>
      <Group title={t("designer.props.behavior")}>
        <Toggle path={[...base, "required"]} label={t("experience.field.required")} checked={f.required} helpKey="designer.help.required" onChange={(v) => store.setField([...base, "required"], v ? true : "", { removeWhenEmpty: true })} />
        {numeric && (
          <>
            <TextField path={[...base, "min"]} label={t("experience.field.min")} helpKey="designer.help.range" />
            <TextField path={[...base, "max"]} label={t("experience.field.max")} helpKey="designer.help.range" />
          </>
        )}
      </Group>
      <AdvancedSection>
        <PropertyNameField path={[...base, "id"]} label={t("experience.field.id")} helpKey="designer.help.fieldId" fieldLabel={f.label} />
        <TextField path={[...base, "when"]} label={t("blocks.when")} helpKey="designer.help.when" ltr />
        {f.type !== "password" && f.type !== "checkbox" && f.type !== "choice" && <TextField path={[...base, "pattern"]} label={t("designer.props.pattern")} helpKey="designer.help.pattern" ltr />}
      </AdvancedSection>
    </>
  );
}

function BlockProperties({ node }: { node: BlockNode }) {
  const t = useT();
  const store = useStore();
  const styles = useStyles();
  const ctl = useController();
  const { model } = ctl;
  const required = isRequiredPart(model, node);
  const dp = node.dataPath;
  const when = !required && node.kind !== "spacer" && node.kind !== "field" && dp && <TextField path={[...dp, "when"]} label={t("blocks.when")} helpKey="designer.help.when" ltr />;
  const more = when ? <AdvancedSection>{when}</AdvancedSection> : null;
  let body: ReactNode = null;
  if (node.virtual || !dp) {
    body = (
      <>
        <p className={styles.note}>{node.kind === "part" ? t("designer.props.partVirtual") : t("blocks.props.virtual")}</p>
        {node.kind === "part" && <PartProperties part={node.part} />}
      </>
    );
  } else {
    switch (node.kind) {
      case "text":
        body = (
          <>
            <Group title={t("designer.props.content")}>
              <LangField path={[...dp, "text"]} label={t("blocks.text.text")} helpKey="designer.help.text" hint={t("blocks.text.hint")} multiline required />
              <SelectField path={[...dp, "style"]} label={t("blocks.text.style")} helpKey="designer.help.style" emptyLabel={t("blocks.style.body")} options={TEXT_STYLES.filter((x) => x !== "body").map((x) => ({ value: x, label: t(`blocks.style.${x}`) }))} />
            </Group>
            {more}
          </>
        );
        break;
      case "field":
        body = <FieldProps base={dp} f={node.field!} />;
        break;
      case "image":
        body = (
          <>
            <Group title={t("designer.props.content")}>
              <TextField path={[...dp, "image"]} label={t("blocks.image.path")} helpKey="designer.help.image" ltr required placeholder="assets/image.png" />
              {str(node.raw.image) === "" && (
                <p className={styles.note} role="note" data-image-empty="">
                  {t("designer.image.choose")}
                </p>
              )}
            </Group>
            <Group title={t("designer.props.layout")}>
              <SelectField path={[...dp, "align"]} label={t("blocks.image.align")} helpKey="designer.help.align" emptyLabel={t("blocks.align.auto")} options={IMAGE_ALIGNS.filter((x) => x !== "start").map((x) => ({ value: x, label: t(`blocks.align.${x}`) }))} />
              <HeightField path={[...dp, "height"]} label={t("blocks.image.height")} />
            </Group>
            {more}
          </>
        );
        break;
      case "link":
        body = (
          <>
            <Group title={t("designer.props.content")}>
              <LangField path={[...dp, "link"]} label={t("blocks.link.text")} helpKey="designer.help.linkText" refType="text" required />
              <TextField path={[...dp, "url"]} label={t("blocks.link.url")} helpKey="designer.help.linkUrl" ltr required refType="any" placeholder="https://" />
            </Group>
            {more}
          </>
        );
        break;
      case "action":
        body = (
          <>
            <Group title={t("designer.props.content")}>
              <LangField path={[...dp, "label"]} label={t("blocks.action.label")} helpKey="designer.help.actionLabel" required />
            </Group>
            <Group title={t("designer.props.behavior")}>
              <SelectField path={[...dp, "run"]} label={t("blocks.action.run")} helpKey="designer.help.actionRun" required options={ACTION_RUNS.map((x) => ({ value: x, label: t(`blocks.run.${x}`) }))} />
              {str(node.raw.action !== null && typeof node.raw.action === "object" ? (node.raw.action as Record<string, unknown>).run : "") === "" && (
                <p className={styles.note} role="note" data-run-empty="">
                  {t("designer.action.chooseRun")}
                </p>
              )}
              <TextField path={[...dp, "arguments"]} label={t("blocks.action.arguments")} helpKey="designer.help.actionArgs" ltr placeholder="Server=[DB_SERVER],[DB_PORT]" />
            </Group>
          </>
        );
        break;
      case "group":
        body = (
          <>
            <Group title={t("designer.props.content")}>
              <LangField path={[...dp, "group"]} label={t("blocks.group.heading")} helpKey="designer.help.groupHeading" refType="text" required />
            </Group>
            {more}
          </>
        );
        break;
      case "columns": {
        const n = node.columns.length;
        const lastBusy = (node.columns[n - 1]?.length ?? 0) > 0;
        body = (
          <>
            <Group title={t("designer.props.layout")}>
              <p className={styles.note}>{t("blocks.columns.count", { n })}</p>
              <div className={styles.row}>
                <Button size="small" icon={<Add16Regular />} disabled={n >= 3} onClick={() => store.edit((d) => d.insertItem([...dp, "columns"], []))}>
                  {t("blocks.columns.add")}
                </Button>
                <Button size="small" icon={<Subtract16Regular />} disabled={n <= 2 || lastBusy} onClick={() => store.edit((d) => d.removeItem([...dp, "columns"], n - 1, false))}>
                  {t("blocks.columns.remove")}
                </Button>
              </div>
              {n > 2 && lastBusy && <p className={styles.note}>{t("blocks.columns.removeBusy")}</p>}
            </Group>
            {more}
          </>
        );
        break;
      }
      case "spacer":
        body = (
          <Group title={t("designer.props.layout")}>
            <SelectField path={[...dp, "spacer"]} label={t("blocks.spacer.size")} helpKey="designer.help.spacer" required options={SPACER_SIZES.map((x) => ({ value: x, label: t(`blocks.size.${x}`) }))} />
          </Group>
        );
        break;
      case "part":
        body = (
          <>
            <p className={styles.note}>{t("blocks.props.part")}</p>
            <PartProperties part={node.part} />
            {node.part === "logLink" && <p className={styles.note}>{t("designer.props.partFooter")}</p>}
            {more}
          </>
        );
        break;
    }
  }
  return (
    <>
      <div className={styles.head}>
        <h3 className={styles.title} dir="auto">
          {iconOfNode(node)}
          {isolateRuns(ctl.blockName(node))}
        </h3>
        <p className={styles.sub}>{t("designer.props.element")}</p>
      </div>
      {required && (
        <p className={styles.lock} role="note">
          <LockClosed16Regular />
          {t("designer.props.locked", { name: node.part ? t(`blocks.part.${node.part}`) : "" })}
        </p>
      )}
      {body}
      <div className={styles.footer}>
        <MoveMenu
          node={node}
          trigger={({ disabled }) => (
            <Button size="small" appearance="outline" disabledFocusable={disabled}>
              {t("designer.moveTo")}
            </Button>
          )}
        />
        <Button size="small" appearance="outline" icon={<Copy16Regular />} disabledFocusable={!ctl.canDuplicate(node)} onClick={() => ctl.duplicate(node)}>
          {t("designer.duplicate")}
        </Button>
        <Button size="small" appearance="outline" icon={<Delete16Regular />} disabledFocusable={!ctl.canDelete(node)} onClick={() => ctl.remove(node)}>
          {t("designer.delete")}
        </Button>
      </div>
    </>
  );
}

function ScreenProperties() {
  const t = useT();
  const store = useStore();
  const styles = useStyles();
  const ctl = useController();
  const actions = useContext(PageActionsContext);
  const { model, target } = ctl;
  const base = model.base;
  const std = target.kind === "standard" ? target.name : undefined;
  const hideable = std !== undefined && HIDEABLE.includes(std);
  return (
    <>
      <div className={styles.head}>
        <h3 className={styles.title}>{std ? t(`experience.page.${std}`) : model.title || t("experience.newPageTitle")}</h3>
        <p className={styles.sub}>{t("designer.props.screen")}</p>
      </div>
      <Group title={t("designer.props.content")}>
        <LangField path={[...base, "title"]} label={t("blocks.screen.title")} helpKey="designer.help.screenTitle" placeholder={std ? t(`experience.page.${std}`) : undefined} required={!std} builtIn={std ? "title" : undefined} />
        <LangField path={[...base, "description"]} label={t("blocks.screen.description")} helpKey="designer.help.screenDescription" builtIn={std ? "description" : undefined} />
        {std === "license" && <TextField path={["product", "license"]} label={t("designer.props.licenseFile")} helpKey="designer.help.licenseFile" ltr refType="file" placeholder="LICENSE.md" />}
        {std === "finish" && <LaunchProgramField label={t("experience.finish.launch")} helpKey="designer.help.launch" ltr refType="file" />}
        {std === "finish" && freeParts(model).includes("launchApp") && (
          <Button size="small" appearance="outline" icon={<Add16Regular />} onClick={() => ctl.add({ id: "part-launchApp", kind: "part", simple: true, part: "launchApp" })}>
            {t("designer.launch.add")}
          </Button>
        )}
      </Group>
      {std === "welcome" && freeParts(model).some(isHeroPart) && (
        <div className={styles.group} data-welcome-removed="">
          <p className={styles.note}>{t("designer.welcome.removed")}</p>
          <div className={styles.row}>
            {freeParts(model)
              .filter(isHeroPart)
              .map((part) => (
                <Button key={part} size="small" appearance="outline" icon={<Add16Regular />} onClick={() => ctl.add({ id: `part-${part}`, kind: "part", simple: true, part })}>
                  {t(`blocks.part.${part}`)}
                </Button>
              ))}
          </div>
        </div>
      )}
      <Group title={t("designer.props.layout")}>
        <Toggle path={[...base, "card"]} label={t("designer.props.card")} checked={model.card} helpKey="designer.props.cardHelp" onChange={(v) => store.setField([...base, "card"], v === (std ? SCREEN_CARD[std] : true) ? "" : v, { removeWhenEmpty: true })} />
        {std && (
          <Toggle path={[...base, "description"]} label={t("designer.props.subtitleOff")} checked={model.descriptionSet && model.description === ""} helpKey="designer.props.subtitleOffHelp" onChange={(v) => store.setField([...base, "description"], v ? "" : "", { removeWhenEmpty: !v })} />
        )}
        {model.buttons.some((b) => !b.virtual) && (
          <div className={styles.row}>
            <Button size="small" appearance="outline" onClick={() => store.edit(resetButtons(model))}>
              {t("designer.button.reset")}
            </Button>
            <span className={styles.note}>{t("designer.button.resetTip")}</span>
          </div>
        )}
      </Group>
      {std && (
        <Group title={t("designer.props.behavior")}>
          {hideable ? (
            <div className={styles.toggle}>
              <Switch label={t("designer.props.show")} checked={!model.hidden} onChange={(_, d) => store.setField([...base, "hidden"], d.checked ? "" : true, { removeWhenEmpty: true })} />
              <HelpButton path={[...base, "hidden"]} helpKey="designer.help.hidden" />
            </div>
          ) : (
            <p className={styles.lock}>
              <LockClosed16Regular />
              {t(std === "license" ? "designer.flow.lockedLicense" : "designer.flow.locked")}
            </p>
          )}
        </Group>
      )}
      {!std && (
        <AdvancedSection>
          <TextField path={[...base, "id"]} label={t("experience.page.id")} helpKey="designer.help.pageId" ltr required />
          <TextField path={[...base, "when"]} label={t("experience.page.when")} helpKey="designer.help.pageWhen" ltr />
        </AdvancedSection>
      )}
      {actions && (
        <div className={styles.footer}>
          <Button size="small" appearance="outline" icon={<ArrowLeft16Regular className="mirror" />} disabledFocusable={actions.index === 0} onClick={() => actions.move(actions.index - 1)}>
            {t("designer.flow.moveEarlier")}
          </Button>
          <Button size="small" appearance="outline" icon={<ArrowRight16Regular className="mirror" />} disabledFocusable={actions.index >= actions.count - 1} onClick={() => actions.move(actions.index + 1)}>
            {t("designer.flow.moveLater")}
          </Button>
          <Button size="small" appearance="outline" icon={<Delete16Regular />} onClick={() => actions.remove()}>
            {t("designer.flow.delete")}
          </Button>
        </div>
      )}
    </>
  );
}

/** Properties of the selected element, or of the screen when nothing is selected. Folds into a rail. */
export function Properties({ open = true, onToggle }: { open?: boolean; onToggle?: () => void }) {
  const ctl = useController();
  const t = useT();
  const styles = useStyles();
  if (!open) {
    return (
      <section className={styles.rail} aria-label={t("designer.props")} data-designer-rail="props">
        <CollapseButton open={false} onToggle={() => onToggle?.()} side="end" labelOpen={t("designer.pane.props.expand")} labelClose={t("designer.pane.props.collapse")} />
      </section>
    );
  }
  return (
    <section className={styles.root} aria-label={t("designer.props")} data-designer-props="">
      {onToggle && (
        <div className={styles.collapse}>
          <CollapseButton open onToggle={onToggle} side="end" labelOpen={t("designer.pane.props.expand")} labelClose={t("designer.pane.props.collapse")} />
        </div>
      )}
      <Outline />
      {ctl.selectedNode ? (
        <BlockProperties key={ctl.selectedNode.key} node={ctl.selectedNode} />
      ) : ctl.selectedButton ? (
        <ButtonProperties key={ctl.selectedButton.key} item={ctl.selectedButton} />
      ) : ctl.selectedBuiltin ? (
        <BuiltinProperties key={ctl.selectedBuiltin} id={ctl.selectedBuiltin} />
      ) : (
        <ScreenProperties />
      )}
    </section>
  );
}
