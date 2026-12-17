import { Badge, Button, Input, Popover, PopoverSurface, PopoverTrigger, Text, Textarea, Tooltip, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { Braces16Regular, Folder16Regular, Search16Regular, Translate16Regular, Warning16Regular } from "@fluentui/react-icons";
import { useCallback, useEffect, useId, useMemo, useRef, useState, type KeyboardEvent, type ReactNode } from "react";
import { checkTokens, filterGroups, insertAt, localizedDescription, replacesValue, useReferences, type ReferenceGroup, type ReferenceItem, type RefType } from "../state/references";
import { BASE_FOLDERS, readyInstallDirs, resolveInstallDirPreview, setBaseFolder } from "../state/installDir";
import { InstalledFilePanel } from "./InstalledFilePicker";
import { NewTranslationPanel } from "./NewTranslationPanel";
import { useStudio, useT } from "../state/context";
import type { StringKey } from "../i18n";

const useStyles = makeStyles({
  root: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalXXS, minWidth: 0 },
  areaWrap: { position: "relative", display: "flex", minWidth: 0 },
  area: { width: "100%", "& textarea": { paddingInlineEnd: "32px" } },
  areaButton: { position: "absolute", insetBlockStart: "2px", insetInlineEnd: "2px" },
  mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
  surface: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalXS, padding: tokens.spacingHorizontalS, width: "360px", maxWidth: "90vw" },
  inner: { margin: 0, padding: 0, listStyleType: "none" },
  list: { display: "flex", flexDirection: "column", maxHeight: "260px", overflowY: "auto", margin: 0, padding: 0, listStyleType: "none" },
  group: { padding: `${tokens.spacingVerticalXS} ${tokens.spacingHorizontalS}`, color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200, fontWeight: tokens.fontWeightSemibold },
  option: {
    display: "flex", flexDirection: "column", gap: "1px", textAlign: "start", cursor: "pointer", border: "none", background: "transparent", color: "inherit", font: "inherit",
    paddingBlock: tokens.spacingVerticalXXS, paddingInline: tokens.spacingHorizontalS, borderRadius: tokens.borderRadiusMedium,
    ":hover": { backgroundColor: tokens.colorNeutralBackground1Hover },
  },
  active: { backgroundColor: tokens.colorNeutralBackground1Selected },
  optionLine: { display: "flex", flexWrap: "wrap", columnGap: tokens.spacingHorizontalS, alignItems: "baseline", minWidth: 0 },
  insertText: { fontFamily: "var(--installo-font-mono, Consolas, monospace)", fontSize: tokens.fontSizeBase200, direction: "ltr", unicodeBidi: "isolate", overflowWrap: "anywhere" },
  desc: { color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200, overflowWrap: "anywhere" },
  note: { padding: tokens.spacingHorizontalS, color: tokens.colorNeutralForeground3 },
  footer: { display: "flex", flexWrap: "wrap", gap: tokens.spacingHorizontalXS, borderTop: `1px solid ${tokens.colorNeutralStroke2}`, paddingTop: tokens.spacingVerticalXS },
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
  /**
   * Offer "Installed file..." (a picker of the files the installer puts in the install folder). Default: for the types `file`,
   * `path` and `any`. The chosen path is inserted (for `file` and `path` it replaces the value).
   */
  installedFiles?: boolean;
  /** Offer "New translation..." and "Make this text translatable...". Default: for the type `text`. */
  translatable?: boolean;
  /** Content shown under the input (for example the live preview of an install folder). */
  below?: ReactNode;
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
  const { value, onChange, onBlur, type = "any", placeholder, label, ltr, multiline, disabled, contentAfter, className, plain, choices, choicesOnly, replace, installedFiles, translatable, below, ...fieldProps } = props;
  const t = useT();
  const styles = useStyles();
  const { locale, project } = useStudio();
  const [open, setOpen] = useState(false);
  const [view, setView] = useState<"list" | "files" | "translate">("list");
  const [make, setMake] = useState(false);
  const offerFiles = !plain && (installedFiles ?? (type === "file" || type === "path" || type === "any"));
  const offerTranslate = !plain && (translatable ?? type === "text");
  const [query, setQuery] = useState("");
  const [active, setActive] = useState(0);
  const caret = useRef<{ start: number; end: number } | undefined>(undefined);
  const inputRef = useRef<HTMLInputElement & HTMLTextAreaElement>(null);
  const listId = useId();
  const hasToken = !plain && value.includes("${");
  const catalog = useReferences(open || hasToken);

  const installGroups = useMemo(() => {
    if (type !== "installDir") return [];
    const { manufacturer, name } = project.product;
    const ready: ReferenceGroup = {
      id: "installdir-ready",
      title: t("inputs.dir.group.ready"),
      items: readyInstallDirs().map((v, n) => ({
        name: v, insert: v, kind: "choice", type: "path", mode: "replace" as const,
        description: t(`inputs.dir.ready.${n}` as StringKey),
        value: resolveInstallDirPreview(v, manufacturer || "Company", name || "Product", { x86: project.platform === "x86", perUser: project.scope === "perUser" }),
      })),
    };
    const bases: ReferenceGroup = {
      id: "installdir-bases",
      title: t("inputs.dir.group.bases"),
      items: BASE_FOLDERS.map((b) => ({ name: b.name, insert: `[${b.name}]`, kind: "choice", type: "path", mode: "root" as const, description: t(`inputs.dir.base.${b.key}` as StringKey), value: b.path })),
    };
    return [ready, bases];
  }, [type, project.product, project.platform, project.scope, t]);
  const groups = useMemo(() => {
    const own = choices ? filterGroups(choices, "any", query) : [];
    if (choicesOnly) return own;
    const fixed = filterGroups(installGroups, "any", query);
    return catalog ? [...own, ...fixed, ...filterGroups(catalog.groups, type, query)] : [...own, ...fixed];
  }, [catalog, type, query, choices, choicesOnly, installGroups]);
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
    setView("list");
    setQuery("");
    refocus(caret.current?.end);
  }, [refocus]);

  const choose = (item: ReferenceItem) => {
    let next: string;
    let pos: number;
    if (item.mode === "root") {
      next = setBaseFolder(value, item.name);
      pos = next.length;
    } else if (item.mode === "replace" || (replace ?? replacesValue(type))) {
      next = item.insert;
      pos = next.length;
    } else {
      const c = caret.current ?? { start: value.length, end: value.length };
      ({ value: next, caret: pos } = insertAt(value, c.start, c.end, item.insert));
    }
    onChange(next);
    caret.current = { start: pos, end: pos };
    setOpen(false);
    setView("list");
    setQuery("");
    refocus(pos);
  };

  /** Puts a path or a reference from a panel in the field: instead of the value, or at the caret. */
  const place = (text: string, instead: boolean) => {
    choose({ name: text, insert: text, kind: "choice", type: "path", description: "", mode: instead ? "replace" : undefined });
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
        {view === "files" ? (
          <InstalledFilePanel onBack={() => setView("list")} onClose={close} onPick={(p) => place(p, type !== "any")} />
        ) : view === "translate" ? (
          <NewTranslationPanel
            make={make}
            initialText={make ? value : ""}
            onBack={() => setView("list")}
            onCancel={close}
            onSaved={(_, ref) => place(ref, make || value.trim() === "")}
          />
        ) : (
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
          {(offerFiles || offerTranslate) && (
            <div className={styles.footer}>
              {offerFiles && (
                <Tooltip content={t("inputs.file.hint")} relationship="description">
                  <Button appearance="subtle" size="small" icon={<Folder16Regular />} onClick={() => setView("files")}>
                    {t("inputs.file.open")}
                  </Button>
                </Tooltip>
              )}
              {offerTranslate && plainText && (
                <Tooltip content={t("value.createKeyHint")} relationship="description">
                  <Button appearance="subtle" size="small" icon={<Translate16Regular />} onClick={() => { setMake(true); setView("translate"); }}>
                    {t("inputs.tr.make")}
                  </Button>
                </Tooltip>
              )}
              {offerTranslate && (
                <Button appearance="subtle" size="small" icon={<Translate16Regular />} onClick={() => { setMake(false); setView("translate"); }}>
                  {t("inputs.tr.new")}
                </Button>
              )}
            </div>
          )}
        </div>
        )}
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
      {below}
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
