import { Input, makeStyles } from "@fluentui/react-components";
import type { ReactNode } from "react";
import { FieldShell, type CommonProps } from "../../components/fields";
import { useCommitDraft } from "../system/parts";

const useStyles = makeStyles({ mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)" } });

export interface CommitFieldProps extends CommonProps {
  value: string;
  /** Called with the text when the user leaves the field or presses Enter. */
  onCommit: (value: string) => void;
  placeholder?: string;
  message?: string;
  contentAfter?: ReactNode;
  /** The text is not changed by the document while typing. */
  type?: "text" | "url";
}

/** A text field with its own commit rule (for values that are not a plain key of the document). */
export function CommitField({ value, onCommit, placeholder, message, contentAfter, ltr, type, ...shell }: CommitFieldProps) {
  const styles = useStyles();
  const d = useCommitDraft(value, onCommit);
  return (
    <FieldShell {...shell} ltr={ltr} message={message}>
      <Input
        value={d.draft}
        dir={ltr ? "ltr" : undefined}
        className={ltr ? styles.mono : undefined}
        placeholder={placeholder}
        type={type}
        contentAfter={contentAfter as never}
        onChange={(_, data) => d.onChange(data.value)}
        onBlur={d.onBlur}
        onKeyDown={(e) => e.key === "Enter" && onCommit(d.draft)}
      />
    </FieldShell>
  );
}
