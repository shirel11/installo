import { Button, Link, makeStyles, tokens } from "@fluentui/react-components";
import { CheckmarkCircle20Filled, Circle20Regular, Warning20Filled } from "@fluentui/react-icons";
import type { ReactElement } from "react";
import { Screen, Section } from "../components/layout";
import { NAV, countByGroup, countByPage, pageOfPath, type PageId } from "../doc/nav";
import type { StringKey } from "../i18n";
import { useStore, useStudio, useT } from "../state/context";
import { tally } from "../state/problems";
import { useProductName } from "../state/references";
import { space, typeScale } from "../theme/tokens";
import { LastBuildBlock } from "./overview/LastBuild";
import { SuggestionsBlock } from "./overview/Suggestions";

const useStyles = makeStyles({
  summary: { margin: 0, ...typeScale.subtitle },
  list: { listStyle: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column" },
  row: { display: "grid", gridTemplateColumns: "24px minmax(0, 1fr)", columnGap: space.s3, alignItems: "start", paddingBlock: space.s3, borderBottom: `1px solid ${tokens.colorNeutralStroke2}` },
  icon: { display: "flex", paddingBlockStart: "2px" },
  done: { color: tokens.colorStatusSuccessForeground1 },
  todo: { color: tokens.colorNeutralForeground3 },
  problem: { color: tokens.colorStatusWarningForeground1 },
  text: { display: "flex", flexDirection: "column", gap: space.s1, minWidth: 0 },
  name: { ...typeScale.bodyStrong, justifyContent: "flex-start", textAlign: "start" },
  detail: { margin: 0, ...typeScale.body, color: tokens.colorNeutralForeground2 },
  problems: { display: "flex", alignItems: "center", gap: space.s3, flexWrap: "wrap", ...typeScale.body },
  next: { display: "flex", alignItems: "center", gap: space.s3, flexWrap: "wrap", margin: 0, ...typeScale.body },
});

type RowStatus = "done" | "todo" | "optional" | "problem";

interface Row {
  id: string;
  page: PageId;
  title: StringKey;
  status: RowStatus;
  detail: string;
}

/** Top-level keys that count as system changes, and how many entries each holds. */
const SYSTEM_KEYS = ["services", "registry", "environment", "firewall", "urlReservations", "scheduledTasks", "permissions", "configEdits", "scripts", "iis", "sql", "com", "fonts", "certificates", "iniFiles", "eventLogs", "instrumentation", "drivers", "instances"] as const;

const OUTPUT_LABELS: Record<string, StringKey> = { intune: "out.intune", winget: "out.winget", sbom: "out.sbom", psadt: "out.psadt", answers: "out.answers", msix: "out.msix", admx: "admx.section" };

const countOf = (v: unknown): number => (Array.isArray(v) ? v.length : v !== null && typeof v === "object" ? Object.keys(v).length : v === undefined || v === null ? 0 : 1);

/** What is configured and what is left, read from the open project. Nothing here is stored: it is all derived. */
export function OverviewScreen() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const p = s.project;
  const raw = p.raw;
  const pages = countByPage(s.problems);
  const productComplete = !!(p.product.name && p.product.manufacturer && p.product.version);
  const has = (k: string) => raw[k] !== undefined;
  const problemsOn = (...ids: PageId[]) => ids.reduce((n, id) => n + (pages[id]?.count ?? 0), 0);

  const systemKeys = SYSTEM_KEYS.filter((k) => has(k));
  const systemCount = systemKeys.reduce((n, k) => n + Math.max(1, countOf(raw[k])), 0);
  const systemGroup = NAV.find((g) => g.id === "system")!;
  const systemProblems = countByGroup(systemGroup, pages).count;
  const prerequisites = countOf(raw.prerequisites);
  const outputs = raw.outputs !== null && typeof raw.outputs === "object" ? (raw.outputs as Record<string, unknown>) : {};
  const outputNames = Object.keys(OUTPUT_LABELS).filter((k) => outputs[k] !== undefined && outputs[k] !== false).map((k) => t(OUTPUT_LABELS[k]!));

  const rows: Row[] = [
    {
      id: "product",
      page: "product",
      title: "overview.product",
      status: problemsOn("product") > 0 ? "problem" : productComplete ? "done" : "todo",
      detail: productComplete ? t("overview.productDone") : t("overview.productTodo"),
    },
    {
      id: "files",
      page: "files",
      title: "overview.files",
      status: problemsOn("files") > 0 ? "problem" : p.files.length > 0 ? "done" : "todo",
      detail: p.files.length > 0 ? t("overview.filesDone", { count: p.files.length }) : t("overview.filesTodo"),
    },
    {
      id: "shortcuts",
      page: "shortcuts",
      title: "overview.shortcuts",
      status: problemsOn("shortcuts") > 0 ? "problem" : p.shortcuts.length > 0 ? "done" : "optional",
      detail: p.shortcuts.length > 0 ? t("overview.shortcutsDone", { count: p.shortcuts.length }) : t("overview.shortcutsTodo"),
    },
    {
      id: "prerequisites",
      page: "prerequisites",
      title: "overview.prerequisites",
      status: problemsOn("prerequisites") > 0 ? "problem" : prerequisites > 0 ? "done" : "optional",
      detail: prerequisites > 0 ? t("overview.prerequisitesDone", { count: prerequisites }) : t("overview.prerequisitesTodo"),
    },
    {
      id: "screens",
      page: "experience",
      title: "overview.screens",
      status: problemsOn("experience") > 0 ? "problem" : has("ui") || has("pages") ? "done" : "optional",
      detail: has("ui") || has("pages") ? t("overview.screensDone") : t("overview.screensTodo"),
    },
    ...(systemKeys.length > 0
      ? [
          {
            id: "system",
            page: pageOfPath([systemKeys[0]!]),
            title: "overview.system" as StringKey,
            status: (systemProblems > 0 ? "problem" : "done") as RowStatus,
            detail: t("overview.systemDone", { count: systemCount }),
          },
        ]
      : []),
    {
      id: "signing",
      page: "signing",
      title: "overview.signing",
      status: problemsOn("signing") > 0 ? "problem" : has("signing") ? "done" : "optional",
      detail: has("signing") ? t("overview.signingDone") : t("overview.signingTodo"),
    },
    {
      id: "outputs",
      page: "outputs",
      title: "overview.outputs",
      status: problemsOn("outputs") > 0 ? "problem" : outputNames.length > 0 ? "done" : "optional",
      detail: outputNames.length > 0 ? t("overview.outputsDone", { names: outputNames.join(", ") }) : t("overview.outputsTodo"),
    },
  ];

  const statusLabel: Record<RowStatus, StringKey> = { done: "overview.statusDone", todo: "overview.statusTodo", optional: "overview.statusOptional", problem: "overview.statusProblem" };
  const icon: Record<RowStatus, ReactElement> = {
    done: <CheckmarkCircle20Filled className={styles.done} />,
    todo: <Circle20Regular className={styles.todo} />,
    optional: <Circle20Regular className={styles.todo} />,
    problem: <Warning20Filled className={styles.problem} />,
  };

  const scopeText: Record<string, StringKey> = { perMachine: "overview.scopeAll", perUser: "overview.scopeUser", dual: "overview.scopeDual" };
  const platformText: Record<string, StringKey> = { x64: "overview.platformX64", x86: "overview.platformX86", arm64: "overview.platformArm64" };
  const scope = p.scope ? t(scopeText[p.scope] ?? "overview.scopeUnset") : t("overview.scopeUnset");
  const platform = p.platform ? (platformText[p.platform] ? t(platformText[p.platform]!) : p.platform) : t("overview.platformUnset");
  const total = tally(s.problems).toFix;
  const productName = useProductName();
  const name = productName || t("shell.untitled");
  const nextRow = rows.find((r) => r.status === "todo") ?? rows.find((r) => r.status === "problem");

  return (
    <Screen title={t("overview.title")} intro={t("overview.intro")}>
      <p className={styles.summary}>
        <bdi>{name}</bdi>
        {p.product.version ? <> <bdi className="ltr">{p.product.version}</bdi></> : null}
        {" - "}
        {t("overview.summary", { scope, platform })}
      </p>
      <p className={styles.next} role="status">
        {nextRow ? (
          <>
            <span>{t("overview.next", { step: t(nextRow.title) })}</span>
            <Button appearance="secondary" size="small" onClick={() => store.navigatePage(nextRow.page)}>{t("overview.nextGo")}</Button>
          </>
        ) : (
          <span>{t("overview.ready")}</span>
        )}
      </p>
      <Section title={t("overview.checklist")}>
        <ul className={styles.list} aria-label={t("overview.checklist")}>
          {rows.map((r) => (
            <li key={r.id} className={styles.row}>
              <span className={styles.icon} role="img" aria-label={t(statusLabel[r.status])}>{icon[r.status]}</span>
              <div className={styles.text}>
                <Link as="button" className={styles.name} onClick={() => store.navigatePage(r.page)} aria-label={t("overview.open", { page: t(r.title) })}>
                  {t(r.title)}
                </Link>
                <p className={styles.detail}>{r.detail}</p>
              </div>
            </li>
          ))}
        </ul>
      </Section>
      <SuggestionsBlock />
      <LastBuildBlock />
      <Section title={t("overview.problems")}>
        <div className={styles.problems} role="status">
          <span>{total === 0 ? t("overview.problemsNone") : t("overview.problemsSome", { count: total })}</span>
          {total > 0 && (
            <Button appearance="secondary" size="small" onClick={() => store.setProblemsOpen(true)}>
              {t("overview.showProblems")}
            </Button>
          )}
        </div>
      </Section>
    </Screen>
  );
}
