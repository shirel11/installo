import { Button, Checkbox, Field, Input, Link, MessageBar, MessageBarBody, Radio, RadioGroup, makeStyles, tokens } from "@fluentui/react-components";
import { useEffect, useRef, useState } from "react";
import { RpcFailure } from "../host/client";
import type { InspectProjectResult, ScanFolderResult } from "../host/rpcTypes";
import type { StringKey } from "../i18n";
import { useStore, useT } from "../state/context";
import {
  answersFromProject,
  buildProjectEdits,
  defaultShortcutLocations,
  folderSource,
  guessName,
  isValidVersion,
  toExeName,
  withDefaults,
  type ShortcutLocation,
  type TemplateId,
  type WizardAnswers,
} from "./wizard";

const useStyles = makeStyles({
  form: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalM, maxWidth: "640px" },
  top: { display: "flex", justifyContent: "space-between", alignItems: "baseline", gap: tokens.spacingHorizontalM, flexWrap: "wrap" },
  steps: { display: "flex", gap: tokens.spacingHorizontalM, listStyle: "none", margin: 0, padding: 0, flexWrap: "wrap" },
  step: { color: tokens.colorNeutralForeground2 },
  stepNow: { color: tokens.colorNeutralForeground1, fontWeight: tokens.fontWeightSemibold },
  why: { margin: 0, color: tokens.colorNeutralForeground2 },
  row: { display: "flex", gap: tokens.spacingHorizontalS, alignItems: "flex-end" },
  grow: { flexGrow: 1 },
  nav: { display: "flex", gap: tokens.spacingHorizontalS, alignItems: "center", flexWrap: "wrap" },
  h3: { margin: 0, fontSize: tokens.fontSizeBase400 },
  h4: { margin: 0, fontSize: tokens.fontSizeBase300, outlineStyle: "none" },
  code: { fontFamily: tokens.fontFamilyMonospace, backgroundColor: tokens.colorNeutralBackground3, padding: "2px 6px", borderRadius: tokens.borderRadiusSmall, direction: "ltr", display: "inline-block", unicodeBidi: "isolate" },
  list: { margin: 0, paddingInlineStart: tokens.spacingHorizontalXL, display: "flex", flexDirection: "column", gap: tokens.spacingVerticalXS },
  note: { color: tokens.colorNeutralForeground2, fontSize: tokens.fontSizeBase200 },
});

type StepId = "source" | "product" | "files" | "shortcuts" | "screens" | "summary";
const STEPS: { id: StepId; title: StringKey; why: StringKey }[] = [
  { id: "source", title: "start.wiz.stepSource", why: "start.wiz.whySource" },
  { id: "product", title: "start.wiz.stepProduct", why: "start.wiz.whyProduct" },
  { id: "files", title: "start.wiz.stepFiles", why: "start.wiz.whyFiles" },
  { id: "shortcuts", title: "start.wiz.stepShortcuts", why: "start.wiz.whyShortcuts" },
  { id: "screens", title: "start.wiz.stepScreens", why: "start.wiz.whyScreens" },
  { id: "summary", title: "start.wiz.stepSummary", why: "start.wiz.whySummary" },
];

const KIND_TITLE: Record<string, StringKey> = {
  desktop: "start.tplWpf",
  console: "start.tplConsole",
  service: "start.tplService",
  worker: "start.tplService",
  aspnet: "start.tplAspnet",
};

type Reading = { status: "idle" | "reading" | "ok" | "unavailable" | "failed" | "noApp"; message?: string };
type Scan = { status: "idle" | "scanning" | "ok" | "unavailable"; result?: ScanFolderResult };

function formatSize(bytes: number): string {
  if (bytes >= 1024 * 1024) return (bytes / (1024 * 1024)).toFixed(1) + " MB";
  return Math.max(1, Math.round(bytes / 1024)) + " KB";
}

export interface OnboardingWizardProps {
  /** Starts from a template card; the details come from the user. */
  template?: TemplateId;
  /** Starts from a project or solution file (relative to the YAML file); it is read right away. */
  project?: string;
  onCancel: () => void;
}

/**
 * The onboarding wizard of both start paths: Source, Product, Files, Shortcuts, Installer screens and Summary.
 * Every step is prefilled and can be skipped; "Skip the wizard" creates the project with the defaults at once.
 * Project reading and folder scanning use the host rpcs and fall back to manual entry when they are unavailable.
 */
export function OnboardingWizard({ template, project, onCancel }: OnboardingWizardProps) {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const tpl = template ?? "wpf";
  const [stepIndex, setStepIndex] = useState(0);
  const [a, setA] = useState<WizardAnswers>({
    template: tpl,
    folder: "publish/",
    name: "",
    manufacturer: "",
    scope: "perMachine",
    shortcut: false,
    exe: "",
    version: "1.0.0",
    shortcutLocations: defaultShortcutLocations(tpl),
    launchAfterInstall: tpl === "wpf",
  });
  const [projectPath, setProjectPath] = useState(project ?? "");
  const [reading, setReading] = useState<Reading>({ status: "idle" });
  const [inspection, setInspection] = useState<InspectProjectResult | undefined>(undefined);
  const [selected, setSelected] = useState(0);
  const [scan, setScan] = useState<Scan>({ status: "idle" });
  const [licenseOn, setLicenseOn] = useState(false);
  const exeTouched = useRef(false);
  const scanBroken = useRef(false);
  const headingRef = useRef<HTMLHeadingElement>(null);
  const step = STEPS[stepIndex]!;
  const set = (patch: Partial<WizardAnswers>) => setA((x) => ({ ...x, ...patch }));
  const uriParam = () => {
    const uri = store.getState().uri;
    return uri ? { uri } : {};
  };

  const applyProject = (res: InspectProjectResult, index: number) => {
    const p = res.projects[index];
    if (!p) return;
    setSelected(index);
    exeTouched.current = false;
    setA((x) => answersFromProject(p, x));
  };

  const inspect = (path: string) => {
    const file = path.trim();
    if (file === "") return;
    setReading({ status: "reading" });
    store.client.rpc<InspectProjectResult>("installo/inspectProject", { ...uriParam(), path: file }).then(
      (res) => {
        const apps = res.projects.map((p, i) => ({ p, i })).filter((x) => x.p.appKind !== "library");
        if (apps.length === 0) {
          setInspection(undefined);
          setReading({ status: "noApp" });
          return;
        }
        setInspection(res);
        setReading({ status: "ok", message: file });
        applyProject(res, apps.some((x) => x.i === res.main) ? res.main : apps[0]!.i);
      },
      (e: unknown) => {
        setInspection(undefined);
        if (e instanceof RpcFailure && e.unavailable) setReading({ status: "unavailable" });
        else setReading({ status: "failed", message: e instanceof Error ? e.message : String(e) });
      },
    );
  };

  // A project file chosen on the start screen is read once, right away.
  const started = useRef(false);
  useEffect(() => {
    if (project && !started.current) {
      started.current = true;
      inspect(project);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  // Count the files of the folder whenever it changes (after a short pause while typing).
  useEffect(() => {
    if (a.folder.trim() === "") return;
    if (scanBroken.current) {
      setScan({ status: "unavailable" });
      return;
    }
    let live = true;
    const timer = setTimeout(() => {
      setScan((s) => ({ status: "scanning", result: s.result }));
      store.client.rpc<ScanFolderResult>("installo/scanFolder", { ...uriParam(), folder: folderSource(a.folder) }).then(
        (result) => {
          if (!live) return;
          setScan({ status: "ok", result });
          const first = result.executables[0]?.path;
          if (first && !exeTouched.current) setA((x) => (result.executables.some((e) => e.path.toLowerCase() === x.exe.toLowerCase()) ? x : { ...x, exe: first }));
        },
        (e: unknown) => {
          if (!live) return;
          if (e instanceof RpcFailure && e.unavailable) scanBroken.current = true;
          setScan({ status: "unavailable" });
        },
      );
    }, 250);
    return () => {
      live = false;
      clearTimeout(timer);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [a.folder]);

  // Move the focus to the step heading so keyboard and screen reader users land on the new step.
  useEffect(() => {
    headingRef.current?.focus();
  }, [stepIndex]);

  const onFolder = (folder: string) => {
    // The name follows the folder until the user types their own (or a project filled it in).
    setA((x) => {
      const auto = x.name === "" || x.name === guessName(x.folder);
      const guess = guessName(folder);
      return { ...x, folder, name: auto ? guess : x.name };
    });
  };
  const pickFolder = () => store.client.pickFiles("folder", false).then((r) => r[0] && onFolder(r[0]));
  const pickProjectFile = () =>
    store.client.pickFiles("file", false).then((r) => {
      if (!r[0]) return;
      setProjectPath(r[0]);
      inspect(r[0]);
    });

  const create = (answers: WizardAnswers) => {
    const done = withDefaults(answers);
    store.edit((d) => buildProjectEdits(d.text, done));
    store.navigate("product");
  };

  const versionBad = (a.version ?? "").trim() !== "" && !isValidVersion(a.version ?? "");
  const canNext = step.id === "product" ? a.name.trim() !== "" && a.manufacturer.trim() !== "" && !versionBad : true;
  const apps = inspection ? inspection.projects.map((p, i) => ({ p, i })).filter((x) => x.p.appKind !== "library") : [];
  const executables = scan.result?.executables ?? [];
  const locations = a.shortcutLocations ?? [];
  const toggleLocation = (loc: ShortcutLocation, on: boolean) => set({ shortcutLocations: on ? [...locations.filter((l) => l !== loc), loc] : locations.filter((l) => l !== loc) });
  const effective = withDefaults(a);
  const hasService = a.template === "service" || a.template === "aspnet";

  return (
    <section aria-labelledby="wizard-title" className={styles.form}>
      <div className={styles.top}>
        <h3 id="wizard-title" className={styles.h3}>{t("start.wiz.title")}</h3>
        <Link as="button" onClick={() => create(a)}>{t("start.wiz.skipAll")}</Link>
      </div>
      <ol className={styles.steps} aria-label={t("start.steps")}>
        {STEPS.map((s, i) => (
          <li key={s.id} className={i === stepIndex ? styles.stepNow : styles.step} aria-current={i === stepIndex ? "step" : undefined}>
            {i + 1}. {t(s.title)}
          </li>
        ))}
      </ol>
      <h4 ref={headingRef} tabIndex={-1} className={styles.h4}>{t(step.title)}</h4>
      <p className={styles.why}>{t(step.why)}</p>

      {step.id === "source" && (
        <>
          <div className={styles.row}>
            <Field label={t("start.wiz.projectFile")} hint={t("start.wiz.projectFileHint")} className={styles.grow}>
              <Input value={projectPath} dir="ltr" onChange={(_, d) => setProjectPath(d.value)} onKeyDown={(e) => e.key === "Enter" && inspect(projectPath)} />
            </Field>
            <Button onClick={pickProjectFile}>{t("start.wiz.chooseFile")}</Button>
            <Button disabled={projectPath.trim() === "" || reading.status === "reading"} onClick={() => inspect(projectPath)}>{t("start.wiz.read")}</Button>
          </div>
          <div role="status">
            {reading.status === "reading" && <MessageBar intent="info"><MessageBarBody>{t("start.wiz.reading")}</MessageBarBody></MessageBar>}
            {reading.status === "ok" && <MessageBar intent="success"><MessageBarBody>{t("start.wiz.readOk", { file: reading.message ?? "" })}</MessageBarBody></MessageBar>}
            {reading.status === "unavailable" && <MessageBar intent="warning"><MessageBarBody>{t("start.wiz.unavailable")}</MessageBarBody></MessageBar>}
            {reading.status === "noApp" && <MessageBar intent="warning"><MessageBarBody>{t("start.wiz.noApp")}</MessageBarBody></MessageBar>}
            {reading.status === "failed" && <MessageBar intent="error"><MessageBarBody>{t("start.wiz.readFailed", { message: reading.message ?? "" })}</MessageBarBody></MessageBar>}
          </div>
          {inspection && apps.length > 1 && (
            <Field label={t("start.wiz.pickProject")}>
              <RadioGroup value={String(selected)} onChange={(_, d) => applyProject(inspection, Number(d.value))}>
                {apps.map(({ p, i }) => (
                  <Radio key={p.path} value={String(i)} label={`${p.name} (${t(KIND_TITLE[p.appKind] ?? "start.tplWpf")})`} />
                ))}
              </RadioGroup>
            </Field>
          )}
          <div className={styles.row}>
            <Field label={t("start.wiz.outputFolder")} hint={t("start.wiz.outputFolderHint")} className={styles.grow}>
              <Input value={a.folder} dir="ltr" onChange={(_, d) => onFolder(d.value)} />
            </Field>
            <Button onClick={pickFolder}>{t("start.choose")}</Button>
          </div>
        </>
      )}

      {step.id === "product" && (
        <>
          <Field label={t("product.name")} required><Input value={a.name} onChange={(_, d) => set({ name: d.value })} /></Field>
          <Field label={t("product.manufacturer")} required><Input value={a.manufacturer} onChange={(_, d) => set({ manufacturer: d.value })} /></Field>
          <Field label={t("product.version")} hint={t("product.versionHint")} validationState={versionBad ? "error" : "none"} validationMessage={versionBad ? t("start.wiz.versionBad") : undefined}>
            <Input value={a.version ?? ""} dir="ltr" onChange={(_, d) => set({ version: d.value })} />
          </Field>
          <Field label={t("product.scope")}>
            <RadioGroup value={a.scope} onChange={(_, d) => set({ scope: d.value as WizardAnswers["scope"] })}>
              <Radio value="perMachine" label={`${t("scope.perMachine")} - ${t("scope.perMachineNote")}`} />
              <Radio value="perUser" label={`${t("scope.perUser")} - ${t("scope.perUserNote")}`} />
            </RadioGroup>
          </Field>
        </>
      )}

      {step.id === "files" && (
        <>
          <div className={styles.row}>
            <Field label={t("start.folder")} hint={t("start.folderHint")} className={styles.grow}>
              <Input value={a.folder} dir="ltr" onChange={(_, d) => onFolder(d.value)} />
            </Field>
            <Button onClick={pickFolder}>{t("start.choose")}</Button>
          </div>
          <div role="status">
            {scan.status === "scanning" && <MessageBar intent="info"><MessageBarBody>{t("start.wiz.scanning")}</MessageBarBody></MessageBar>}
            {scan.status === "ok" && scan.result?.exists && (
              <MessageBar intent="success"><MessageBarBody>{t("start.wiz.filesFound", { count: scan.result.fileCount, size: `\u2066${formatSize(scan.result.totalBytes)}\u2069` })}</MessageBarBody></MessageBar>
            )}
            {scan.status === "ok" && scan.result && !scan.result.exists && (
              <MessageBar intent="warning">
                <MessageBarBody>
                  {t("start.wiz.noFolder")} {t("start.wiz.noFolderHint")} <code className={styles.code}>dotnet publish -c Release</code>
                </MessageBarBody>
              </MessageBar>
            )}
            {scan.status === "unavailable" && <MessageBar intent="info"><MessageBarBody>{t("start.wiz.scanUnavailable")}</MessageBarBody></MessageBar>}
          </div>
          <span className={styles.note}>{t("start.wiz.pdbNote")}</span>
        </>
      )}

      {step.id === "shortcuts" && (
        <>
          <Field label={t("start.exe")} hint={t("start.exeHint")}>
            <Input
              value={a.exe}
              dir="ltr"
              list="wizard-exe-list"
              onChange={(_, d) => {
                exeTouched.current = true;
                set({ exe: d.value });
              }}
            />
          </Field>
          <datalist id="wizard-exe-list">{executables.map((e) => <option key={e.path} value={e.path} />)}</datalist>
          {a.exe.trim() === "" && <span className={styles.note}>{t("start.wiz.noExe")}</span>}
          <Field label={t("start.wiz.shortcutName")}>
            <Input value={a.shortcutName ?? ""} placeholder={a.name} onChange={(_, d) => set({ shortcutName: d.value })} />
          </Field>
          <div className={styles.row}>
            <Field label={t("start.wiz.icon")} className={styles.grow}>
              <Input value={a.icon ?? ""} dir="ltr" onChange={(_, d) => set({ icon: d.value })} />
            </Field>
            <Button onClick={() => store.client.pickFiles("file", false, ["ico"]).then((r) => r[0] && set({ icon: r[0] }))}>{t("start.wiz.chooseFile")}</Button>
          </div>
          <Checkbox label={t("start.wiz.onDesktop")} checked={locations.includes("desktop")} onChange={(_, d) => toggleLocation("desktop", !!d.checked)} />
          <Checkbox label={t("start.wiz.inStartMenu")} checked={locations.includes("startMenu")} onChange={(_, d) => toggleLocation("startMenu", !!d.checked)} />
        </>
      )}

      {step.id === "screens" && (
        <>
          <Checkbox checked disabled label={`${t("start.wiz.pageWelcome")} (${t("start.wiz.always")})`} />
          <Checkbox
            label={t("start.wiz.pageLicense")}
            checked={licenseOn}
            onChange={(_, d) => {
              setLicenseOn(!!d.checked);
              if (!d.checked) set({ license: "" });
            }}
          />
          {licenseOn && (
            <div className={styles.row}>
              <Field label={t("start.wiz.licenseFile")} className={styles.grow}>
                <Input value={a.license ?? ""} dir="ltr" onChange={(_, d) => set({ license: d.value })} />
              </Field>
              <Button onClick={() => store.client.pickFiles("file", false).then((r) => r[0] && set({ license: r[0] }))}>{t("start.wiz.chooseFile")}</Button>
            </div>
          )}
          <Checkbox checked disabled label={`${t("start.wiz.pageFolder")} (${t("start.wiz.always")})`} />
          <Checkbox checked disabled label={`${t("start.wiz.pageReady")} (${t("start.wiz.always")})`} />
          <Checkbox label={t("start.wiz.pageLaunch")} checked={!!a.launchAfterInstall} disabled={a.exe.trim() === ""} onChange={(_, d) => set({ launchAfterInstall: !!d.checked })} />
          <span className={styles.note}>{t("start.wiz.pagesNote")}</span>
        </>
      )}

      {step.id === "summary" && (
        <ul className={styles.list}>
          <li>{t("start.wiz.sumProduct", { name: effective.name, version: effective.version ?? "1.0.0", manufacturer: effective.manufacturer })}</li>
          <li>{t("start.wiz.sumFiles", { folder: effective.folder })}</li>
          <li>
            {locations.length > 0 && effective.exe !== ""
              ? t("start.wiz.sumShortcuts", { places: [locations.includes("desktop") && t("start.wiz.onDesktop"), locations.includes("startMenu") && t("start.wiz.inStartMenu")].filter(Boolean).join(", ") })
              : t("start.wiz.sumNoShortcuts")}
          </li>
          <li>{a.license?.trim() ? t("start.wiz.sumLicense", { file: a.license.trim() }) : t("start.wiz.sumNoLicense")}</li>
          {a.launchAfterInstall && <li>{t("start.wiz.sumLaunch", { exe: effective.exe })}</li>}
          {hasService && <li>{t("start.wiz.sumService", { exe: effective.exe })}</li>}
        </ul>
      )}

      <div className={styles.nav}>
        <Button onClick={() => (stepIndex === 0 ? onCancel() : setStepIndex(stepIndex - 1))}>{stepIndex === 0 ? t("common.cancel") : t("common.back")}</Button>
        {step.id !== "summary" ? (
          <>
            <Button appearance="primary" disabled={!canNext} onClick={() => setStepIndex(stepIndex + 1)}>{t("common.next")}</Button>
            <Button appearance="subtle" title={t("start.wiz.skipHint")} onClick={() => setStepIndex(stepIndex + 1)}>{t("start.wiz.skip")}</Button>
          </>
        ) : (
          <Button appearance="primary" onClick={() => create(a)}>{t("start.create")}</Button>
        )}
      </div>
    </section>
  );
}
