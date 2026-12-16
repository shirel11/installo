import { Button, MessageBar, MessageBarBody, Spinner, makeStyles, tokens } from "@fluentui/react-components";
import { ArrowSync16Regular } from "@fluentui/react-icons";
import { useCallback, useEffect, useState } from "react";
import { useStore, useStudio, useT } from "../../state/context";
import type { StudioStore } from "../../state/store";
import { space, typeScale } from "../../theme/tokens";
import { isFolderSource, normSource, scanFolder } from "../autoDetect";

/** Result of `installo/detectVersion`. */
export interface DetectedVersion {
  exists: boolean;
  version: string | null;
  source: "FileVersion" | "ProductVersion" | "Assembly" | null;
  file: string | null;
}

export type VersionState = { status: "none" } | { status: "loading" } | { status: "unavailable" } | { status: "done"; path: string; result: DetectedVersion };

const SOURCE_KEY = { FileVersion: "product.detectSourceFile", ProductVersion: "product.detectSourceProduct", Assembly: "product.detectSourceAssembly" } as const;

const baseName = (p: string) => p.replace(/\\/g, "/").split("/").pop()?.toLowerCase() ?? "";

/**
 * The program file the build reads the version from, as a path relative to the project: the file source of the first
 * file rule that is an .exe, else the executable of the first folder source that a shortcut points at (or the first one).
 */
export async function findProgramFile(store: StudioStore, files: Array<{ source: string }>, shortcutTargets: string[]): Promise<string | undefined> {
  const wanted = shortcutTargets.map(baseName).filter(Boolean);
  for (const f of files) {
    if (/[*?]/.test(f.source) || isFolderSource(f.source)) continue;
    if (/\.exe$/i.test(f.source)) return normSource(f.source, false);
  }
  let first: string | undefined;
  for (const f of files) {
    if (!f.source || /[*?]/.test(f.source) || !isFolderSource(f.source)) continue;
    const folder = normSource(f.source, true);
    const scan = await scanFolder(store, folder);
    if (scan === "unavailable") return undefined;
    if (!scan) continue;
    const exes = scan.executables.map((e) => e.path);
    const hit = exes.find((p) => wanted.includes(baseName(p)));
    if (hit) return folder + hit;
    first ??= exes[0] ? folder + exes[0] : undefined;
  }
  return first;
}

/** Asks the server for the version of the program file; refreshes when the file rules or shortcuts change, or on demand. */
export function useProgramVersion(enabled: boolean): { state: VersionState; refresh: () => void } {
  const store = useStore();
  const { project } = useStudio();
  const [tick, setTick] = useState(0);
  const [state, setState] = useState<VersionState>({ status: "none" });
  const key = JSON.stringify([project.files.map((f) => f.source), project.shortcuts.map((s) => s.target)]);
  useEffect(() => {
    if (!enabled) {
      setState({ status: "none" });
      return;
    }
    let live = true;
    setState({ status: "loading" });
    void (async () => {
      const path = await findProgramFile(store, project.files, project.shortcuts.map((s) => s.target));
      if (!live) return;
      if (!path) return setState({ status: "none" });
      try {
        const uri = store.getState().uri;
        const result = await store.client.rpc<DetectedVersion>("installo/detectVersion", { ...(uri ? { uri } : {}), path });
        if (live) setState({ status: "done", path, result });
      } catch {
        if (live) setState({ status: "unavailable" });
      }
    })();
    return () => {
      live = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [enabled, key, tick, store]);
  return { state, refresh: useCallback(() => setTick((n) => n + 1), []) };
}

const useStyles = makeStyles({
  row: { display: "flex", alignItems: "center", gap: space.s2, color: tokens.colorNeutralForeground2, ...typeScale.caption },
  version: { fontWeight: tokens.fontWeightSemibold, color: tokens.colorNeutralForeground1 },
});

/** Shows the version found in the program file, and a clear message when there is none or the file is missing. */
export function ProgramVersion() {
  const t = useT();
  const styles = useStyles();
  const { state, refresh } = useProgramVersion(true);
  if (state.status === "none" || state.status === "unavailable") return null;
  if (state.status === "loading") return <Spinner size="tiny" label={t("product.detecting")} labelPosition="after" />;
  const { path, result } = state;
  const name = path.split("/").pop() ?? path;
  if (!result.exists) {
    return (
      <MessageBar intent="warning" role="status">
        <MessageBarBody>{t("product.detectMissing", { file: path })}</MessageBarBody>
      </MessageBar>
    );
  }
  if (!result.version) {
    return (
      <MessageBar intent="warning" role="status">
        <MessageBarBody>{t("product.detectNone", { file: name })}</MessageBarBody>
      </MessageBar>
    );
  }
  return (
    <div className={styles.row} role="status">
      <span>
        {t("product.detected", { file: name })} <bdi dir="ltr" className={styles.version}>{result.version}</bdi>
        {result.source ? ` (${t(SOURCE_KEY[result.source])})` : ""}
      </span>
      <Button size="small" appearance="subtle" icon={<ArrowSync16Regular />} aria-label={t("product.detectRefresh")} onClick={refresh} />
    </div>
  );
}
