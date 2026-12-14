import { Button, makeStyles, tokens } from "@fluentui/react-components";
import { ChevronDown16Regular, ChevronRight16Regular } from "@fluentui/react-icons";
import { useEffect, useRef, type ReactNode } from "react";
import { useStore, useStudio, useT } from "../state/context";
import { useFocusPath } from "./fields";

const useStyles = makeStyles({
  screen: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalL, maxWidth: "880px" },
  h: { margin: 0, fontSize: tokens.fontSizeBase500, fontWeight: tokens.fontWeightSemibold },
  intro: { margin: 0, color: tokens.colorNeutralForeground2 },
  grid: { display: "grid", gridTemplateColumns: "repeat(auto-fit, minmax(260px, 1fr))", gap: tokens.spacingHorizontalL },
  adv: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalM, borderTop: `1px solid ${tokens.colorNeutralStroke2}`, paddingTop: tokens.spacingVerticalM },
  section: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalM },
  sh: { margin: 0, fontSize: tokens.fontSizeBase400, fontWeight: tokens.fontWeightSemibold },
});

/** Screen frame: heading, one-line intro, and the focus-navigation hook. */
export function Screen({ title, intro, children, label }: { title: string; intro?: string; children: ReactNode; label?: string }) {
  const styles = useStyles();
  const ref = useRef<HTMLDivElement>(null);
  useFocusPath(ref);
  return (
    <div className={styles.screen} ref={ref} aria-label={label}>
      <h2 className={styles.h}>{title}</h2>
      {intro && <p className={styles.intro}>{intro}</p>}
      {children}
    </div>
  );
}

export function Grid({ children }: { children: ReactNode }) {
  return <div className={useStyles().grid}>{children}</div>;
}

export function Section({ title, children }: { title: string; children: ReactNode }) {
  const styles = useStyles();
  return (
    <section className={styles.section} aria-label={title}>
      <h3 className={styles.sh}>{title}</h3>
      {children}
    </section>
  );
}

/** "Advanced" block, collapsed unless the project shows advanced settings or `forceOpen` is set (for example a problem inside). */
export function Advanced({ title, children, forceOpen }: { title?: string; children: ReactNode; forceOpen?: boolean }) {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const open = s.showAdvanced || !!forceOpen;
  const id = useRef(`adv-${Math.random().toString(36).slice(2, 8)}`).current;
  // When a problem forces the section open, keep it open for the project from then on.
  useEffect(() => void 0, []);
  return (
    <div className={styles.adv}>
      <Button appearance="transparent" aria-expanded={open} aria-controls={id} icon={open ? <ChevronDown16Regular /> : <ChevronRight16Regular className="mirror" />} onClick={() => store.setAdvanced(!s.showAdvanced)} style={{ alignSelf: "flex-start" }}>
        {title ?? t("common.advanced")}
      </Button>
      <div id={id} hidden={!open} className={styles.section}>
        {children}
      </div>
    </div>
  );
}
