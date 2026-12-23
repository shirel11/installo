import { Button, Field, Input, MessageBar, MessageBarBody, Select, Tooltip, makeStyles, tokens } from "@fluentui/react-components";
import { useEffect, useState } from "react";
import { Screen, Section } from "../components/layout";
import { space, typeScale } from "../theme/tokens";
import { useStore, useStudio, useT } from "../state/context";
import type { StringKey } from "../i18n";
import { rpcMessage, replaceDocument } from "../state/serverTools";
import { ImportReview, type ImportKind } from "./ImportFlow";
import { OnboardingWizard } from "./OnboardingWizard";
import type { TemplateId } from "./wizard";

const useStyles = makeStyles({
  row: { display: "grid", gridTemplateColumns: "minmax(0, 1fr) auto", columnGap: space.s4, alignItems: "center", paddingBlock: space.s3, borderBottom: `1px solid ${tokens.colorNeutralStroke2}` },
  list: { listStyle: "none", margin: 0, padding: 0 },
  name: { display: "block", ...typeScale.bodyStrong },
  text: { display: "block", ...typeScale.body, color: tokens.colorNeutralForeground2 },
  lead: { display: "flex", alignItems: "center", gap: space.s4, flexWrap: "wrap", justifyContent: "space-between" },
  form: { gridColumn: "1 / -1", display: "flex", gap: space.s3, alignItems: "flex-end", flexWrap: "wrap", paddingBlockStart: space.s3 },
  import: { display: "flex", gap: space.s3, alignItems: "flex-end", flexWrap: "wrap" },
  error: { margin: 0, color: tokens.colorStatusDangerForeground1, ...typeScale.body },
});

const TEMPLATES: { id: TemplateId; title: StringKey; text: StringKey }[] = [
  { id: "wpf", title: "start.tplWpf", text: "start.tplWpfText" },
  { id: "service", title: "start.tplService", text: "start.tplServiceText" },
  { id: "aspnet", title: "start.tplAspnet", text: "start.tplAspnetText" },
  { id: "console", title: "start.tplConsole", text: "start.tplConsoleText" },
];

interface ServerTemplate {
  id: string;
  title: string;
  description: string;
}

/** Server templates the wizard already covers (desktop, service, ASP.NET Core, console); the rest are offered as "More templates". */
const COVERED = /^(wpf|winforms|winui3|console|service|worker|aspnetcore.*)$/;

const KINDS: { id: ImportKind; label: StringKey }[] = [
  { id: "wix", label: "imp.kindWix" },
  { id: "msi", label: "imp.kindMsi" },
  { id: "inno", label: "imp.kindInno" },
  { id: "vdproj", label: "imp.kindVdproj" },
];

/** Import of an existing installer: pick the kind and the file; the review screen takes it from there. */
function ImportSection({ onStart }: { onStart: (kind: ImportKind, path: string) => void }) {
  const store = useStore();
  const s = useStudio();
  const t = useT();
  const styles = useStyles();
  const [kind, setKind] = useState<ImportKind>("wix");
  const server = s.languageServer === true;
  const pick = () => void store.client.pickFiles("file", false).then((r) => r[0] && onStart(kind, r[0]));
  const button = (
    <Button disabledFocusable={!server} onClick={pick}>{t("imp.choose")}</Button>
  );
  return (
    <Section title={t("imp.title")} description={t("imp.text")}>
      <div className={styles.import}>
        <Field label={t("imp.kind")}>
          <Select value={kind} onChange={(_, d) => setKind(d.value as ImportKind)}>
            {KINDS.map((k) => (
              <option key={k.id} value={k.id}>{t(k.label)}</option>
            ))}
          </Select>
        </Field>
        {server ? button : <Tooltip content={t("imp.needServer")} relationship="description">{button}</Tooltip>}
      </div>
    </Section>
  );
}

/** One template of the server: a row, and a small form (name, company) that opens when it is chosen. */
function ServerTemplateRow({ tpl }: { tpl: ServerTemplate }) {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const [open, setOpen] = useState(false);
  const [name, setName] = useState("");
  const [company, setCompany] = useState("");
  const [error, setError] = useState<string | undefined>(undefined);
  const create = () => {
    setError(undefined);
    store.client.rpc<{ yaml?: string }>("installo/init", { template: tpl.id, ...(name.trim() ? { name: name.trim() } : {}), ...(company.trim() ? { manufacturer: company.trim() } : {}) }).then(
      (r) => {
        if (!r?.yaml) return setError(t("imp.noYaml"));
        replaceDocument(store, r.yaml);
        store.navigatePage("overview");
      },
      (e: unknown) => setError(rpcMessage(e)),
    );
  };
  return (
    <li className={styles.row}>
      <span>
        <span className={styles.name}>{tpl.title}</span>
        <span className={styles.text}>{tpl.description}</span>
      </span>
      <Button aria-expanded={open} aria-label={t("start.useTemplate", { name: tpl.title })} onClick={() => setOpen(!open)}>{t("start.use")}</Button>
      {open && (
        <div className={styles.form}>
          <Field label={t("start.tplName")}><Input value={name} onChange={(_, d) => setName(d.value)} /></Field>
          <Field label={t("start.tplCompany")}><Input value={company} onChange={(_, d) => setCompany(d.value)} /></Field>
          <Button appearance="secondary" onClick={create}>{t("start.tplCreate")}</Button>
          {error && <p className={styles.error} role="alert">{error}</p>}
        </div>
      )}
    </li>
  );
}

/** 7.1 Start: import a Visual Studio project, an existing installer, use a template or open the text. */
export function StartScreen() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const [flow, setFlow] = useState<{ template?: TemplateId; project?: string } | undefined>(undefined);
  // The host asked to start from a solution (for example the Visual Studio command on a solution node): open the wizard on it.
  useEffect(() => {
    if (s.startProject) setFlow({ project: s.startProject });
  }, [s.startProject]);
  const [importing, setImporting] = useState<{ kind: ImportKind; path: string } | undefined>(undefined);
  const [templates, setTemplates] = useState<ServerTemplate[]>([]);
  const blocked = s.project.hasProject || s.readOnly;
  const server = s.languageServer === true;
  const pickProject = () => store.client.pickFiles("file", false).then((r) => r[0] && setFlow({ project: r[0] }));

  useEffect(() => {
    if (!server || blocked) return;
    let live = true;
    store.client.rpc<{ templates?: ServerTemplate[] }>("installo/templates").then(
      (r) => live && setTemplates(Array.isArray(r?.templates) ? r.templates : []),
      () => undefined,
    );
    return () => {
      live = false;
    };
  }, [store, server, blocked]);

  if (flow) return <Screen title={t("start.title")}><OnboardingWizard {...flow} onCancel={() => setFlow(undefined)} /></Screen>;
  if (importing) return <Screen title={t("imp.title")}><ImportReview {...importing} onCancel={() => setImporting(undefined)} /></Screen>;
  const more = templates.filter((x) => !COVERED.test(x.id));
  return (
    <Screen title={t("start.title")} intro={t("start.intro")}>
      {s.project.hasProject && (
        <MessageBar intent="info">
          <MessageBarBody>
            {t("start.hasProject")} <Button appearance="transparent" onClick={() => store.navigatePage("overview")}>{t("start.continue")}</Button>
          </MessageBarBody>
        </MessageBar>
      )}
      {!blocked && (<>
      <Section title={t("start.vs")} description={t("start.vsText")}>
        <div>
          <Button appearance="primary" onClick={pickProject}>{t("start.vsAction")}</Button>
        </div>
      </Section>
      <ImportSection onStart={(kind, path) => setImporting({ kind, path })} />
      <Section title={t("start.templates")}>
        <ul className={styles.list}>
          {TEMPLATES.map((tp) => (
            <li key={tp.id} className={styles.row}>
              <span>
                <span className={styles.name}>{t(tp.title)}</span>
                <span className={styles.text}>{t(tp.text)}</span>
              </span>
              <Button onClick={() => setFlow({ template: tp.id })} aria-label={t("start.useTemplate", { name: t(tp.title) })}>
                {t("start.use")}
              </Button>
            </li>
          ))}
        </ul>
      </Section>
      {more.length > 0 && (
        <Section title={t("start.moreTemplates")}>
          <ul className={styles.list}>
            {more.map((tp) => (
              <ServerTemplateRow key={tp.id} tpl={tp} />
            ))}
          </ul>
        </Section>
      )}
      </>)}
      <Section title={t("start.open")} description={t("start.openText")}>
        <div>
          <Button onClick={() => store.revealText(0)}>{t("start.openAction")}</Button>
        </div>
      </Section>
    </Screen>
  );
}
