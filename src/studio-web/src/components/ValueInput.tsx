import { Badge, Button, Input, Popover, PopoverSurface, PopoverTrigger, Text, Textarea, Tooltip, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { Braces16Regular, Search16Regular, Warning16Regular } from "@fluentui/react-icons";
import { useCallback, useEffect, useId, useMemo, useRef, useState, type KeyboardEvent, type ReactNode } from "react";
import { makeTextKey, checkTokens, filterGroups, insertAt, localizedDescription, replacesValue, textKeysOf, useReferences, type ReferenceGroup, type ReferenceItem, type RefType } from "../state/references";
import { useStore, useStudio, useT } from "../state/context";
import type { StringKey } from "../i18n";

const useStyles = makeStyles({
  root: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalXXS, minWidth: 0 },
  areaWrap: { position: "relative", display: "flex", minWidth: 0 },
  area: { width: "100%", "& textarea": { paddingInlineEnd: "32px" } },
  areaButton: { position: "absolute", insetBlockStart: "2px", insetInlineEnd: "2px" },
  mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
  surface: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalXS, padding: tokens.spacingHorizontalS, width: "340px", maxWidth: "90vw" },
  inner: { margin: 0, padding: 0, listStyleType: "none" },
  list: { display: "flex", flexDirection: "column", maxHeight: "260px", overflowY: "auto", margin: 0, padding: 0, listStyleType: "none" },
  group: { padding: `${tokens.spacingVerticalXS} ${tokens.spacingHorizontalS}`, color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200, fontWeight: tokens.fontWeightSemibold },
  option: {
    display: "flex", flexDirection: "column", gap: "1px", textAlign: "start", cursor: "pointer", border: "none", background: "transparent", color: "inherit", font: "inherit",
    paddingBlock: tokens.spacingVerticalXXS, paddingInline: tokens.spacingHorizontalS, borderRadius: tokens.borderRadiusMedium,
    ":hover": { backgroundColor: tokens.colorNeutralBackground1Hover },
  },
  active: { backgroundColor: tokens.colorNeutralBackground1Selected },
  optionLine: { display: "flex", gap: tokens.spacingHorizontalS, alignItems: "baseline", minWidth: 0 },
  insertText: { fontFamily: "var(--installo-font-mono, Consolas, monospace)", fontSize: tokens.fontSizeBase200, direction: "ltr", unicodeBidi: "isolate", overflowWrap: "anywhere" },
  desc: { color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200, overflowWrap: "anywhere" },
  note: { padding: tokens.spacingHorizontalS, color: tokens.colorNeutralForeground3 },
  footer: { borderTop: `1px solid ${tokens.colorNeutralStroke2}`, paddingTop: tokens.spacingVerticalXS },
  chips: { display: "flex", flexWrap: "wrap", gap: tokens.spacingHorizontalXS, alignItems: "center" },
  warn: { display: "flex", gap: tokens.spacingHorizontalXS, alignItems: "center", flexWrap: "wrap", color: tokens.colorPaletteDarkOrangeForeground1, fontSize: tokens.fontSizeBase200 },
});

export interface ValueInputProps {
  /** The text in the field. */
  value: string;
  /** Called with the whole new text on every change (typing and inserting). */
  onChange: (value: string) => void;
  onBlur?: () => void;
  /**
   * What the field holds; it decides which references the insert list offers (see `RefType`). Default `any`.
   * `feature`, `service` and `account` hold one name: choosing a reference replaces the value. The other types insert at the caret.
   */
  type?: RefType;
  placeholder?: string;
  /** Accessible name when no `Field` wraps the input. A `Field` passes `id` and `aria-labelledby` itself. */
  label?: string;
  /** Left-to-right content (paths, ids). */
  ltr?: boolean;
  multiline?: boolean;
  disabled?: boolean;
  /** Content after the text, before the insert button (for example a "browse" button). */
  contentAfter?: ReactNode;
  className?: string;
  /**
   * Extra choices of the screen (for example the files of the product, registry keys, accounts of services), shown above the project references.
   * Same shape as `installo/references` groups. Searched like the others.
   */
  choices?: ReferenceGroup[];
  /** Show only `choices`, not the project references. */
  choicesOnly?: boolean;
  /** Choosing replaces the whole value instead of inserting at the caret (default: by `type`). */
  replace?: boolean;
  /** Hide the insert button and the checks (the value is plain text). */
  plain?: boolean;
  /** Passed by `Field`. */
  id?: string;
  "aria-labelledby"?: string;
  "aria-describedby"?: string;
  "aria-invalid"?: boolean | "true" | "false";
}

const TITLE_KEYS: Record<string, StringKey> = {
  variables: "value.group.variables",
  assets: "value.group.assets",
  texts: "value.group.texts",
  builtin: "value.group.builtin",
  fields: "value.group.fields",
  searches: "value.group.searches",
  features: "value.group.features",
  services: "value.group.services",
  accounts: "value.group.accounts",
};

/**
 * A text input with an "insert" button (and Ctrl+Space) that opens a searchable, grouped list of what the project defines:
 * variables, assets, text keys, installer values, answers, features, services, accounts. The list is filtered by the field `type`.
 * Free typing is never blocked. `${...}` references in the value are shown as chips and an unknown one gets a warning with a suggestion.
 */
export function ValueInput(props: ValueInputProps) {
  const { value, onChange, onBlur, type = "any", placeholder, label, ltr, multiline, disabled, contentAfter, className, plain, choices, choicesOnly, replace, ...fieldProps } = props;
  const t = useT();
  const styles = useStyles();
  const store = useStore();
  const { doc, locale } = useStudio();
  const [open, setOpen] = useState(false);
  const [query, setQuery] = useState("");
  const [active, setActive] = useState(0);
  const caret = useRef<{ start: number; end: number } | undefined>(undefined);
  const inputRef = useRef<HTMLInputElement & HTMLTextAreaElement>(null);
  const listId = useId();
  const hasToken = !plain && value.includes("${");
  const catalog = useReferences(open || hasToken);

  const groups = useMemo(() => {
    const own = choices ? filterGroups(choices, "any", query) : [];
    if (choicesOnly) return own;
    return catalog ? [...own, ...filterGroups(catalog.groups, type, query)] : own;
  }, [catalog, type, query, choices, choicesOnly]);
  const flat = useMemo(() => groups.flatMap((g) => g.items), [groups]);
  useEffect(() => setActive(0), [query, open]);

  /**
   * Remembers the caret while the field has the focus. When the field is not focused (the list was opened from its button without
   * having clicked into the field) nothing is remembered, so a choice is added at the end. `force` records on blur, when the focus has already moved.
   */
  const remember = (force = false) => {
    const el = inputRef.current;
    if (!el) return;
    if (force || document.activeElement === el) {
      if (typeof el.selectionStart === "number") caret.current = { start: el.selectionStart, end: el.selectionEnd ?? el.selectionStart };
    } else caret.current = undefined;
  };

  /** Puts the focus back in the field with the caret at `pos`. The list closing can take the focus after us, so it checks a few times. */
  const refocus = useCallback((pos?: number) => {
    let tries = 0;
    const attempt = () => {
      const el = inputRef.current;
      if (!el) return;
      if (tries === 0 || document.activeElement !== el) {
        el.focus();
        const at = pos ?? el.value.length;
        try {
          el.setSelectionRange(at, at);
        } catch {
          /* some input types have no selection */
        }
      }
      if (++tries < 4) setTimeout(attempt, tries * 40);
    };
    requestAnimationFrame(attempt);
  }, []);

  const close = useCallback(() => {
    setOpen(false);
    setQuery("");
    refocus(caret.current?.end);
  }, [refocus]);

  const choose = (item: ReferenceItem) => {
    let next: string;
    let pos: number;
    if (replace ?? replacesValue(type)) {
      next = item.insert;
      pos = next.length;
    } else {
      const c = caret.current ?? { start: value.length, end: value.length };
      ({ value: next, caret: pos } = insertAt(value, c.start, c.end, item.insert));
    }
    onChange(next);
    caret.current = { start: pos, end: pos };
    setOpen(false);
    setQuery("");
    refocus(pos);
  };

  const onSearchKey = (e: KeyboardEvent) => {
    if (e.key === "ArrowDown") {
      e.preventDefault();
      setActive((a) => Math.min(a + 1, Math.max(flat.length - 1, 0)));
    } else if (e.key === "ArrowUp") {
      e.preventDefault();
      setActive((a) => Math.max(a - 1, 0));
    } else if (e.key === "Enter") {
      e.preventDefault();
      const item = flat[active];
      if (item) choose(item);
    } else if (e.key === "Escape") {
      e.preventDefault();
      e.stopPropagation();
      close();
    }
  };

  const onFieldKey = (e: KeyboardEvent) => {
    if (!plain && e.ctrlKey && e.key === " ") {
      e.preventDefault();
      remember();
      setOpen(true);
    }
  };

  useEffect(() => {
    const el = document.getElementById(`${listId}-${active}`);
    el?.scrollIntoView?.({ block: "nearest" });
  }, [active, listId, open]);

  const plainText = value.trim() !== "" && !value.includes("${");
  const createKey = () => {
    const key = makeTextKey(value, textKeysOf(doc));
    store.edit((d) => d.set(["texts", key], value));
    onChange("${text:" + key + "}");
    store.notify("info", t("value.createKeyDone", { key }));
    close();
  };

  const checks = hasToken && catalog ? checkTokens(value, catalog) : [];
  const unknown = checks.filter((c) => !c.known);

  const insertButton = plain ? undefined : (
    <Popover open={open} onOpenChange={(_, d) => (d.open ? setOpen(true) : close())} positioning="below-end" trapFocus>
      <PopoverTrigger disableButtonEnhancement>
        <Tooltip content={t("value.insertHint")} relationship="label">
          <Button appearance="transparent" size="small" icon={<Braces16Regular />} disabled={disabled} aria-label={t("value.insert")} onMouseDown={() => remember()} />
        </Tooltip>
      </PopoverTrigger>
      <PopoverSurface aria-label={t("value.insert")}>
        <div className={styles.surface}>
          <Input
            autoFocus
            size="small"
            value={query}
            onChange={(_, d) => setQuery(d.value)}
            onKeyDown={onSearchKey}
            placeholder={t("value.search")}
            aria-label={t("value.searchLabel")}
            aria-controls={listId}
            aria-activedescendant={flat[active] ? `${listId}-${active}` : undefined}
            contentBefore={<Search16Regular />}
          />
          <ul id={listId} className={styles.list} role="listbox" aria-label={t("value.listLabel")}>
            {!catalog && !choicesOnly && flat.length === 0 && <li className={styles.note}>{t("value.loading")}</li>}
            {(catalog || choicesOnly || flat.length > 0) && flat.length === 0 && <li className={styles.note}>{query.trim() !== "" ? t("value.noMatch", { query }) : t("value.empty")}</li>}
            {(() => {
              let n = -1;
              return groups.map((g) => (
                <li key={g.id} role="presentation">
                  <div className={styles.group} role="presentation">
                    {TITLE_KEYS[g.id] ? t(TITLE_KEYS[g.id]!) : g.title}
                  </div>
                  <ul role="presentation" className={styles.inner}>
                    {g.items.map((item) => {
                      const i = ++n;
                      return (
                        <li key={item.insert} role="presentation">
                          <button
                            type="button"
                            id={`${listId}-${i}`}
                            role="option"
                            aria-selected={i === active}
                            tabIndex={-1}
                            className={mergeClasses(styles.option, i === active && styles.active)}
                            onMouseEnter={() => setActive(i)}
                            onClick={() => choose(item)}
                          >
                            <span className={styles.optionLine}>
                              <span className={styles.insertText}>{item.insert}</span>
                              {item.value ? <span className={styles.desc}>{item.value}</span> : null}
                            </span>
                            <span className={styles.desc}>{localizedDescription(t, locale, g.id, item)}</span>
                          </button>
                        </li>
                      );
                    })}
                  </ul>
                </li>
              ));
            })()}
          </ul>
          {type === "text" && plainText && (
            <div className={styles.footer}>
              <Tooltip content={t("value.createKeyHint")} relationship="description">
                <Button appearance="subtle" size="small" onClick={createKey}>
                  {t("value.createKey")}
                </Button>
              </Tooltip>
            </div>
          )}
        </div>
      </PopoverSurface>
    </Popover>
  );

  const after = (
    <>
      {contentAfter}
      {insertButton}
    </>
  );
  const shared = {
    ref: inputRef,
    value,
    placeholder,
    disabled,
    dir: ltr ? ("ltr" as const) : undefined,
    "aria-label": label,
    onBlur: () => {
      remember(true);
      onBlur?.();
    },
    onKeyDown: onFieldKey,
    onKeyUp: () => remember(),
    onClick: () => remember(),
    onSelect: () => remember(),
    ...fieldProps,
  };

  return (
    <div className={mergeClasses(styles.root, className)}>
      {multiline ? (
        <div className={styles.areaWrap}>
          <Textarea {...shared} className={mergeClasses(styles.area, ltr ? styles.mono : undefined)} onChange={(_, d) => onChange(d.value)} resize="vertical" />
          {!plain && <div className={styles.areaButton}>{insertButton}</div>}
        </div>
      ) : (
        <Input {...shared} className={ltr ? styles.mono : undefined} onChange={(_, d) => onChange(d.value)} contentAfter={after as never} />
      )}
      {checks.length > 0 && (
        <div className={styles.chips} role="group" aria-label={t("value.tokens")}>
          {checks.map((c) => (
            <Tooltip key={c.token} content={c.known ? (c.value ? t("value.tokenValue", { token: c.token, value: c.value }) : <bdi dir="ltr">{c.token}</bdi>) : t("value.unknown", { token: c.token })} relationship="description">
              <Badge appearance="outline" color={c.known ? "informative" : "warning"} shape="rounded" className={styles.insertText}>
                <bdi dir="ltr">{c.token}</bdi>
              </Badge>
            </Tooltip>
          ))}
        </div>
      )}
      {unknown.map((c) => (
        <div key={c.token} className={styles.warn} role="note">
          <Warning16Regular />
          <Text size={200}>{c.suggestion ? t("value.unknownSuggest", { token: c.token, suggestion: c.suggestion }) : t("value.unknown", { token: c.token })}</Text>
          {c.suggestion && (
            <Button size="small" appearance="subtle" onClick={() => onChange(value.split(c.token).join(c.suggestion!))}>
              {t("value.useSuggestion", { suggestion: c.suggestion })}
            </Button>
          )}
        </div>
      ))}
    </div>
  );
}
