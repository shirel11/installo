import { Button, Link, makeStyles, tokens } from "@fluentui/react-components";
import { Checkmark16Regular, ChevronDown16Regular, ChevronRight16Regular, Copy16Regular, Lightbulb20Regular } from "@fluentui/react-icons";
import { useEffect, useId, useState, type ReactNode } from "react";
import { useT } from "../state/context";
import { space, typeScale } from "../theme/tokens";

const DOCS = "https://github.com/shirel11/installo/blob/main/docs/";

/** The address of a page of the documentation (`updates.md`, or `cli.md#installo-log`). */
export const docUrl = (page: string): string => DOCS + page;

const SEEN_PREFIX = "installo.guide.";

function wasSeen(id: string): boolean {
  try {
    return window.localStorage.getItem(SEEN_PREFIX + id) === "1";
  } catch {
    return false;
  }
}

function markSeen(id: string): void {
  try {
    window.localStorage.setItem(SEEN_PREFIX + id, "1");
  } catch {
    /* private mode: the guide simply starts open every time */
  }
}

const useStyles = makeStyles({
  root: { display: "flex", flexDirection: "column", gap: space.s2, paddingBlock: space.s2, paddingInline: space.s3, borderInlineStartWidth: "3px", borderInlineStartStyle: "solid", borderInlineStartColor: tokens.colorBrandStroke1, backgroundColor: tokens.colorNeutralBackground2, borderRadius: tokens.borderRadiusMedium, maxWidth: "720px" },
  head: { display: "flex", alignItems: "flex-start", gap: space.s2 },
  icon: { color: tokens.colorBrandForeground1, display: "flex", flexShrink: 0, paddingBlockStart: "2px" },
  purpose: { margin: 0, ...typeScale.body, color: tokens.colorNeutralForeground1, textWrap: "pretty" },
  optional: { margin: 0, ...typeScale.caption, color: tokens.colorNeutralForeground2 },
  toggle: { alignSelf: "flex-start", marginInlineStart: `calc(${space.s2} * -1)` },
  body: { display: "flex", flexDirection: "column", gap: space.s2, paddingInlineStart: space.s3 },
  label: { margin: 0, ...typeScale.bodyStrong },
  text: { margin: 0, ...typeScale.body, textWrap: "pretty" },
  steps: { margin: 0, paddingInlineStart: space.s5, display: "flex", flexDirection: "column", gap: space.s1, ...typeScale.body },
  command: { display: "flex", alignItems: "center", gap: space.s2, flexWrap: "wrap", marginBlockStart: space.s1 },
  sr: { position: "absolute", width: "1px", height: "1px", overflow: "hidden", clip: "rect(0 0 0 0)", whiteSpace: "nowrap" },
  code: { fontFamily: "var(--installo-font-mono, Consolas, monospace)", backgroundColor: tokens.colorNeutralBackground3, border: `1px solid ${tokens.colorNeutralStroke2}`, borderRadius: tokens.borderRadiusSmall, paddingBlock: "2px", paddingInline: space.s2, overflowWrap: "anywhere", direction: "ltr", unicodeBidi: "isolate", textAlign: "left" },
});

/** A command to copy: shown left to right in every language, with a copy button that says "Copied" when it worked. */
export function CopyCommand({ command }: { command: string }) {
  const t = useT();
  const styles = useStyles();
  const [copied, setCopied] = useState(false);
  const copy = () => {
    void navigator.clipboard?.writeText(command).then(
      () => {
        setCopied(true);
        window.setTimeout(() => setCopied(false), 2000);
      },
      () => undefined,
    );
  };
  return (
    <span className={styles.command}>
      <code className={styles.code}>{command}</code>
      <Button size="small" appearance="subtle" icon={copied ? <Checkmark16Regular /> : <Copy16Regular />} aria-label={t("guide.copyCommand")} onClick={copy}>
        {copied ? t("guide.copied") : t("guide.copy")}
      </Button>
      <span role="status" className={styles.sr}>{copied ? t("guide.copied") : ""}</span>
    </span>
  );
}

export interface GuideProps {
  /** Remembers that the guide was seen: the first visit shows it open. */
  id: string;
  /** One sentence: what this is for. */
  purpose: string;
  /** One sentence: when you need it. */
  when: string;
  /** The numbered steps. A step may hold a command to copy as its last part. */
  steps: ReactNode[];
  /** Said when the feature is optional. */
  skip?: string;
  /** A page of the documentation, for example `updates.md`. */
  learnMore?: string;
  /** Opens the guide even on a later visit (the section has nothing in it yet). */
  open?: boolean;
  /** A command to copy, shown under the steps. */
  children?: ReactNode;
}

/**
 * Plain-words help for a part of Build and distribute: what it is for (always visible), and when you need it, how to use it in numbered steps, and a link
 * to the documentation (collapsible). It starts open on the first visit and in an empty section, and closed after that.
 */
export function Guide({ id, purpose, when, steps, skip, learnMore, open: forceOpen, children }: GuideProps) {
  const t = useT();
  const styles = useStyles();
  const panel = useId();
  const [open, setOpen] = useState(() => !!forceOpen || !wasSeen(id));
  // The first visit is over once the guide was shown.
  useEffect(() => markSeen(id), [id]);
  const expanded = open || !!forceOpen;
  return (
    <div className={styles.root}>
      <div className={styles.head}>
        <span className={styles.icon} aria-hidden="true"><Lightbulb20Regular /></span>
        <div>
          <p className={styles.purpose}>{purpose}</p>
          {skip && <p className={styles.optional}>{t("guide.optional")}</p>}
        </div>
      </div>
      <Button className={styles.toggle} appearance="transparent" size="small" aria-expanded={expanded} aria-controls={panel} icon={expanded ? <ChevronDown16Regular /> : <ChevronRight16Regular className="mirror" />} onClick={() => setOpen(!expanded)}>
        {t("guide.toggle")}
      </Button>
      {expanded && (
        <div id={panel} className={styles.body}>
          <div>
            <h4 className={styles.label}>{t("guide.when")}</h4>
            <p className={styles.text}>{when}</p>
          </div>
          <div>
            <h4 className={styles.label}>{t("guide.how")}</h4>
            <ol className={styles.steps}>
              {steps.map((step, i) => (
                <li key={i}>{step}</li>
              ))}
            </ol>
            {children}
          </div>
          {skip && <p className={styles.text}>{skip}</p>}
          {learnMore && (
            <p className={styles.text}>
              <Link href={docUrl(learnMore)} target="_blank" rel="noopener noreferrer">{t("guide.learn")}</Link>
            </p>
          )}
        </div>
      )}
    </div>
  );
}
