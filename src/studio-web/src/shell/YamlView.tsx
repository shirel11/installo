import { Button, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { useEffect, useRef, useState, type KeyboardEvent } from "react";
import { diffLfToEdit, toLf } from "../doc/yamlDoc";
import { useStore, useStudio, useT } from "../state/context";
import { hasTextEditor } from "../state/store";

const LINE_HEIGHT = 18;

const useStyles = makeStyles({
  wrap: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalS, minWidth: 0 },
  fill: { height: "100%", minHeight: 0 },
  buttons: { display: "flex", gap: tokens.spacingHorizontalS },
  pre: {
    margin: 0,
    padding: tokens.spacingHorizontalM,
    border: `1px solid ${tokens.colorNeutralStroke1}`,
    borderRadius: tokens.borderRadiusMedium,
    overflow: "auto",
    maxHeight: "70vh",
    fontFamily: "var(--installo-font-mono, Consolas, monospace)",
    fontSize: tokens.fontSizeBase200,
    direction: "ltr",
    textAlign: "left",
    backgroundColor: tokens.colorNeutralBackground2,
  },
  preFill: { maxHeight: "none", flexGrow: 1, minHeight: 0 },
  area: { height: "70vh", resize: "none", whiteSpace: "pre", lineHeight: `${LINE_HEIGHT}px`, color: tokens.colorNeutralForeground1, backgroundColor: tokens.colorNeutralBackground1 },
  line: { display: "flex", gap: tokens.spacingHorizontalM },
  target: { backgroundColor: tokens.colorNeutralBackground1Selected },
  no: { color: tokens.colorNeutralForeground3, minWidth: "3ch", textAlign: "right", userSelect: "none" },
});

/** The YAML text of the document: read with line numbers, or edited as plain text (the way out when a syntax error blocks the forms). */
export function YamlView({ fill }: { fill?: boolean } = {}) {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const [editing, setEditing] = useState(false);
  return (
    <div className={mergeClasses(styles.wrap, fill && styles.fill)}>
      <div className={styles.buttons}>
        {!s.readOnly && (
          <Button size="small" appearance={!editing && s.doc.errors.length > 0 ? "primary" : "secondary"} onClick={() => setEditing(!editing)}>
            {editing ? t("yaml.doneEditing") : t("yaml.edit")}
          </Button>
        )}
        {hasTextEditor(s) && <Button size="small" onClick={() => store.revealText(0)}>{t("yaml.open")}</Button>}
      </div>
      {editing && !s.readOnly ? <YamlEditor fill={fill} /> : <YamlText fill={fill} />}
    </div>
  );
}

function YamlText({ fill }: { fill?: boolean }) {
  const { text, yamlTarget } = useStudio();
  const t = useT();
  const styles = useStyles();
  const targetLine = useRef<HTMLDivElement>(null);
  const target = yamlTarget ? toLf(text.slice(0, yamlTarget.offset)).split("\n").length - 1 : -1;
  useEffect(() => {
    if (yamlTarget) targetLine.current?.scrollIntoView?.({ block: "center" });
  }, [yamlTarget]);
  return (
    <pre className={mergeClasses(styles.pre, fill && styles.preFill)} tabIndex={0} aria-label={t("yaml.label")}>
      {toLf(text).split("\n").map((l, i) => (
        <div key={i} ref={i === target ? targetLine : undefined} aria-current={i === target ? "location" : undefined} className={mergeClasses(styles.line, i === target && styles.target)}>
          <span className={styles.no} aria-hidden="true">{i + 1}</span>
          <span>{l || " "}</span>
        </div>
      ))}
    </pre>
  );
}

/** A plain text area bound to the whole document. It writes after a short pause and when it loses the focus, like the fields of the forms. */
function YamlEditor({ fill }: { fill?: boolean }) {
  const { text, yamlTarget } = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const area = useRef<HTMLTextAreaElement>(null);
  const [draft, setDraft] = useState(() => toLf(text));
  /** The newest typed text, the text last sent to (or taken from) the document, and the sent texts the document did not show yet. */
  const latest = useRef(draft);
  const synced = useRef(draft);
  const sent = useRef<string[]>([]);
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);

  const take = (lf: string) => {
    clearTimeout(timer.current);
    timer.current = undefined;
    latest.current = synced.current = lf;
    sent.current = [];
    setDraft(lf);
  };

  const commit = () => {
    clearTimeout(timer.current);
    timer.current = undefined;
    const from = synced.current;
    const to = latest.current;
    if (from === to) return;
    synced.current = to;
    sent.current.push(to);
    store.edit((d) => {
      const now = toLf(d.text);
      if (now === from) return diffLfToEdit(d.text, to);
      if (now === to) return []; // an earlier attempt went through and only its answer was lost
      // Someone else changed the text meanwhile: never write over it.
      store.notify("error", store.translate("notice.editNotApplied"));
      take(now);
      return [];
    });
  };
  const commitRef = useRef(commit);
  commitRef.current = commit;
  useEffect(() => () => commitRef.current(), []);

  useEffect(() => {
    const now = toLf(text);
    const own = sent.current.indexOf(now);
    if (own >= 0) sent.current.splice(0, own + 1);
    else if (now !== synced.current) {
      // Changed outside this box (undo, another editor): the document wins.
      if (latest.current !== synced.current) store.notify("error", store.translate("notice.editNotApplied"));
      take(now);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [text]);

  useEffect(() => {
    const el = area.current;
    if (!el) return;
    el.focus();
    if (!yamlTarget) return;
    const before = toLf(store.getState().text.slice(0, yamlTarget.offset));
    el.setSelectionRange(before.length, before.length);
    el.scrollTop = Math.max(0, (before.split("\n").length - 1) * LINE_HEIGHT - el.clientHeight / 2);
  }, [yamlTarget, store]);

  const onKeyDown = (e: KeyboardEvent) => {
    // Undo and redo of the typing belong to this box, not to the host (its page script takes these keys on the window).
    if ((e.ctrlKey || e.metaKey) && !e.altKey && /^[zy]$/i.test(e.key)) e.stopPropagation();
  };
  return (
    <textarea
      ref={area}
      className={mergeClasses(styles.pre, styles.area, fill && styles.preFill)}
      aria-label={t("yaml.editLabel")}
      dir="ltr"
      spellCheck={false}
      value={draft}
      onKeyDown={onKeyDown}
      onBlur={commit}
      onChange={(e) => {
        latest.current = e.target.value;
        setDraft(e.target.value);
        clearTimeout(timer.current);
        timer.current = setTimeout(() => commitRef.current(), 400);
      }}
    />
  );
}
