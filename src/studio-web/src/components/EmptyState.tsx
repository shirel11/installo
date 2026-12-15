import { makeStyles, tokens } from "@fluentui/react-components";
import type { ReactNode } from "react";
import { space, typeScale } from "../theme/tokens";

const useStyles = makeStyles({
  root: { display: "flex", alignItems: "flex-start", gap: space.s3, paddingBlock: space.s2, color: tokens.colorNeutralForeground2 },
  icon: { color: tokens.colorNeutralForeground3, flexShrink: 0, display: "flex", paddingBlockStart: "2px" },
  body: { display: "flex", flexDirection: "column", gap: space.s3, alignItems: "flex-start" },
  title: { margin: 0, ...typeScale.bodyStrong, color: tokens.colorNeutralForeground1 },
  text: { margin: 0, ...typeScale.body, maxWidth: "60ch", textWrap: "pretty" },
});

export interface EmptyStateProps {
  /** One sentence that teaches: what belongs here and why. */
  text: string;
  title?: string;
  icon?: ReactNode;
  /** The one next step, for example an add button. */
  action?: ReactNode;
}

/** Calm empty state, left aligned: it says what this place will hold and offers the next step. Not a card. */
export function EmptyState({ text, title, icon, action }: EmptyStateProps) {
  const styles = useStyles();
  return (
    <div className={styles.root}>
      {icon && <span className={styles.icon} aria-hidden="true">{icon}</span>}
      <div className={styles.body}>
        {title && <h3 className={styles.title}>{title}</h3>}
        <p className={styles.text}>{text}</p>
        {action}
      </div>
    </div>
  );
}
