import { makeStyles, tokens } from "@fluentui/react-components";
import { useLayoutEffect, useRef, useState, type CSSProperties, type KeyboardEvent } from "react";
import type { EditSpec } from "./inlineEdit";

const useStyles = makeStyles({
  box: {
    position: "absolute",
    boxSizing: "border-box",
    margin: 0,
    padding: "0 2px",
    border: "none",
    outline: `2px solid ${tokens.colorBrandStroke1}`,
    outlineOffset: "1px",
    borderRadius: "2px",
    resize: "none",
    overflow: "hidden",
    zIndex: 4,
    pointerEvents: "auto",
  },
});

export interface InlineEditorProps {
  /** The text on the replica that is being edited; it is hidden while the editor is open. */
  element: HTMLElement;
  /** The element the editor is positioned in (the canvas content). */
  container: HTMLElement;
  spec: EditSpec;
  zoom: number;
  rtl: boolean;
  label: string;
  onCommit(value: string): void;
  onCancel(): void;
}

/**
 * Edits one text of the replica where it is drawn: a plain textarea laid over the element with the same font, colors and position.
 * Nothing is written while typing; Enter or leaving the box commits once, Esc drops the change. The store therefore never
 * sees half-typed text and its own debounce has nothing to fight with.
 */
export function InlineEditor({ element, container, spec, zoom, rtl, label, onCommit, onCancel }: InlineEditorProps) {
  const styles = useStyles();
  const ref = useRef<HTMLTextAreaElement>(null);
  const [value, setValue] = useState(spec.value);
  const [box, setBox] = useState<CSSProperties>({});
  const done = useRef(false);

  useLayoutEffect(() => {
    const c = container.getBoundingClientRect();
    const r = element.getBoundingClientRect();
    const cs = getComputedStyle(element);
    const root = element.closest<HTMLElement>("[data-replica-root]");
    const bg = root ? getComputedStyle(root).backgroundColor : undefined;
    const lh = parseFloat(cs.lineHeight);
    setBox({
      left: r.left - c.left - 2,
      top: r.top - c.top,
      width: Math.max(r.width, 120 * zoom) + 4,
      minHeight: Math.max(r.height, (Number.isNaN(lh) ? parseFloat(cs.fontSize) * 1.3 : lh) * zoom),
      font: cs.font,
      fontSize: parseFloat(cs.fontSize) * zoom,
      lineHeight: Number.isNaN(lh) ? undefined : `${lh * zoom}px`,
      color: cs.color,
      backgroundColor: bg,
      textAlign: cs.textAlign as CSSProperties["textAlign"],
      letterSpacing: cs.letterSpacing,
    });
    element.setAttribute("data-editing", "true");
    element.style.visibility = "hidden";
    const el = ref.current;
    el?.focus();
    el?.select();
    return () => {
      element.removeAttribute("data-editing");
      element.style.visibility = "";
    };
  }, [element, container, zoom]);

  // The box grows with its text.
  useLayoutEffect(() => {
    const el = ref.current;
    if (!el) return;
    el.style.height = "0px";
    el.style.height = `${el.scrollHeight}px`;
  }, [value, box]);

  const finish = (commit: boolean) => {
    if (done.current) return;
    done.current = true;
    if (commit) onCommit(value);
    else onCancel();
  };
  const onKeyDown = (e: KeyboardEvent<HTMLTextAreaElement>) => {
    e.stopPropagation();
    if (e.key === "Escape") {
      e.preventDefault();
      finish(false);
    } else if (e.key === "Enter" && !(spec.multiline && e.shiftKey)) {
      e.preventDefault();
      finish(true);
    }
  };
  return (
    <textarea
      ref={ref}
      className={styles.box}
      style={box}
      dir={rtl ? "rtl" : "ltr"}
      rows={1}
      value={value}
      aria-label={label}
      data-designer-chrome=""
      onChange={(e) => setValue(spec.multiline ? e.target.value : e.target.value.replace(/\n/g, " "))}
      onKeyDown={onKeyDown}
      onBlur={() => finish(true)}
      onPointerDown={(e) => e.stopPropagation()}
    />
  );
}
