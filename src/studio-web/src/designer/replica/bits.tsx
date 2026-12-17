import { mergeClasses } from "@fluentui/react-components";
import type { CSSProperties, ReactNode } from "react";
import { useStyles } from "./styles";

/** Text with the "&" mnemonic of the native strings drawn as an underlined letter. */
export function Mn({ text }: { text: string }) {
  const s = useStyles();
  const i = text.search(/&[^&]/);
  if (i < 0) return <>{text.replace(/&&/g, "&")}</>;
  return (
    <>
      {text.slice(0, i)}
      <span className={s.mn}>{text[i + 1]}</span>
      {text.slice(i + 2)}
    </>
  );
}

export function Button({
  text,
  primary,
  link,
  ghost,
  big,
  style,
  kind,
  x,
  extra,
  ...rest
}: {
  text: ReactNode;
  primary?: boolean;
  link?: boolean;
  /** A button the YAML hides, drawn faintly in the designer. */
  ghost?: boolean;
  big?: boolean;
  style?: CSSProperties;
  kind?: string;
  x?: number;
  /** More attributes (the designer's `data-button-path`). */
  extra?: Record<string, string | undefined>;
} & Omit<React.HTMLAttributes<HTMLDivElement>, "style" | "className"> & { ref?: React.Ref<HTMLDivElement> }) {
  const s = useStyles();
  return (
    <div
      role="button"
      data-replica-button={kind}
      data-x={x ?? style?.insetInlineStart}
      className={mergeClasses(s.button, primary && s.primary, link && s.linkButton, ghost && s.ghostButton, big && s.big)}
      style={style}
      {...extra}
      {...rest}
    >
      {text}
    </div>
  );
}

/** Left-to-right text (paths, versions) inside a right to left line: the text keeps its order, the line keeps its alignment. */
export function Ltr({ children }: { children: ReactNode }) {
  return <span dir="ltr" style={{ unicodeBidi: "isolate" }}>{children}</span>;
}

export function Chevron() {
  return (
    <svg width="12" height="12" viewBox="0 0 12 12" aria-hidden="true" style={{ flexShrink: 0 }}>
      <path d="M2 4.2 6 8l4-3.8" fill="none" stroke="currentColor" strokeWidth="1.3" strokeLinecap="round" strokeLinejoin="round" />
    </svg>
  );
}

/** Check box drawn as the installer draws it: a square, ticked when `on`. */
export function CheckRow({ label, on, dataEdit, labelStyle }: { label: ReactNode; on?: boolean; dataEdit?: string; /** The text keys of the field's `appearance`. */ labelStyle?: CSSProperties }) {
  const s = useStyles();
  return (
    <div className={s.checkRow} data-checked={on ? "true" : "false"}>
      <span className={s.box} style={on ? { backgroundColor: "var(--ir-accent)", borderColor: "var(--ir-accent)" } : undefined} aria-hidden="true" />
      <span data-edit={dataEdit} style={labelStyle}>
        {label}
      </span>
    </div>
  );
}
