import { Switch, makeStyles, tokens } from "@fluentui/react-components";
import { useId, type ReactNode } from "react";
import { HelpButton, pathKey } from "../../components/fields";
import type { PathSegment } from "../../doc/yamlDoc";
import type { StringKey } from "../../i18n";
import { useStore } from "../../state/context";
import { space, typeScale } from "../../theme/tokens";

const useStyles = makeStyles({
  row: { display: "flex", flexDirection: "column", gap: space.s1, paddingBlock: space.s3, borderBottom: `1px solid ${tokens.colorNeutralStroke2}` },
  head: { display: "flex", alignItems: "center", gap: space.s1 },
  desc: { margin: 0, paddingInlineStart: "44px", ...typeScale.body, color: tokens.colorNeutralForeground2, maxWidth: "70ch" },
  options: { display: "flex", flexDirection: "column", gap: space.s3, paddingInlineStart: "44px", paddingBlockStart: space.s2 },
});

export interface SwitchRowProps {
  /** Path of the key, for "go to field" and the help button. */
  path: readonly PathSegment[];
  title: string;
  /** One line: what this is and who needs it. */
  description: string;
  checked: boolean;
  onChange: (on: boolean) => void;
  helpKey?: StringKey;
  /** The options of the row. They show only while it is on. */
  children?: ReactNode;
}

/** A setting that is on or off: switch, a line that says what it is for, and its options while it is on. Rows are separated by lines, not boxes. */
export function SwitchRow({ path, title, description, checked, onChange, helpKey, children }: SwitchRowProps) {
  const store = useStore();
  const styles = useStyles();
  const id = useId();
  return (
    <div className={styles.row} data-path={pathKey(path)} onFocus={() => store.setActivePath([...path])}>
      <div className={styles.head}>
        <Switch label={title} checked={checked} onChange={(_, d) => onChange(d.checked)} aria-describedby={id} />
        <HelpButton path={path} helpKey={helpKey} label={title} />
      </div>
      <p id={id} className={styles.desc}>{description}</p>
      {checked && children && <div className={styles.options}>{children}</div>}
    </div>
  );
}
