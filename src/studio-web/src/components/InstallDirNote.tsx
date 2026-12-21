import { Text, makeStyles, tokens } from "@fluentui/react-components";
import { Warning16Regular } from "@fluentui/react-icons";
import { useMemo } from "react";
import { parseInstallDir, resolveInstallDirPreview, type InstallDirIssue } from "../state/installDir";
import { localCatalog, resolveRefs } from "../state/references";
import { useStudio, useT } from "../state/context";

const useStyles = makeStyles({
  root: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalXXS, minWidth: 0 },
  resolves: { display: "flex", flexWrap: "wrap", gap: tokens.spacingHorizontalS, alignItems: "baseline", color: tokens.colorNeutralForeground3 },
  path: { fontFamily: "var(--installo-font-mono, Consolas, monospace)", direction: "ltr", unicodeBidi: "isolate", overflowWrap: "anywhere", color: tokens.colorNeutralForeground1 },
  warn: { display: "flex", gap: tokens.spacingHorizontalXS, alignItems: "flex-start", color: tokens.colorPaletteDarkOrangeForeground1 },
});

/** The explanation of one thing the build would refuse in an install folder. */
function issueText(t: ReturnType<typeof useT>, i: InstallDirIssue): string {
  switch (i.kind) {
    case "noBase":
      return t(i.absolute ? "inputs.dir.noBaseAbsolute" : "inputs.dir.noBase");
    case "unknownBase":
      return t("inputs.dir.unknownBase", { name: i.name });
    case "extraBase":
      return t("inputs.dir.extraBase", { name: i.name });
    case "badProperty":
      return t("inputs.dir.badProperty", { name: i.name });
    case "badSegment":
      return t("inputs.dir.badSegment", { segment: i.segment });
  }
}

/**
 * Under the Install folder input: what the value resolves to on a typical computer, and an explanation (instead of only a build
 * error, INS3004) when the value has a second base folder, an unknown property or a path the build does not accept.
 */
export function InstallDirNote({ value }: { value: string }) {
  const t = useT();
  const styles = useStyles();
  const { project } = useStudio();
  const { manufacturer, name } = project.product;
  const shown = useMemo(() => {
    const cat = localCatalog(project.raw);
    return { m: resolveRefs(manufacturer, cat), n: resolveRefs(name, cat) };
  }, [project.raw, manufacturer, name]);
  const parsed = useMemo(() => parseInstallDir(value), [value]);
  const preview = parsed.issues.length === 0 ? resolveInstallDirPreview(value, shown.m || "Company", shown.n || "Product", { x86: project.platform === "x86", perUser: project.scope === "perUser" }) : "";
  return (
    <div className={styles.root}>
      {preview !== "" && (
        <div className={styles.resolves}>
          <Text size={200}>{t("inputs.dir.resolves")}</Text>
          <bdi className={styles.path}>{preview}</bdi>
        </div>
      )}
      {parsed.issues.map((i, n) => (
        <div key={n} className={styles.warn} role="note">
          <Warning16Regular />
          <Text size={200}>{issueText(t, i)}</Text>
        </div>
      ))}
    </div>
  );
}
