// Small pieces shared by the system pages: a compact input for table cells, and the files the project installs.
import { Input, Select, makeStyles, tokens } from "@fluentui/react-components";
import { useMemo } from "react";
import { useDraft, pathKey } from "../../components/fields";
import type { PathSegment } from "../../doc/yamlDoc";
import { useStore, useStudio } from "../../state/context";
import { space, typeScale } from "../../theme/tokens";
import { joinPath, normTarget } from "../autoDetect";

const useStyles = makeStyles({
  mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
  cell: { minWidth: 0 },
  note: { margin: 0, ...typeScale.body, color: tokens.colorNeutralForeground2, maxWidth: "70ch" },
  warn: { margin: 0, ...typeScale.body, color: tokens.colorPaletteRedForeground1 },
  stack: { display: "flex", flexDirection: "column", gap: space.s2 },
});

export { useStyles as useKitStyles };

/** The text of a scalar. */
export const str = (v: unknown): string => (typeof v === "string" ? v : typeof v === "number" || typeof v === "boolean" ? String(v) : "");

/**
 * The files the project installs as paths relative to the install folder, for pickers. Only single files with a
 * known extension are listed: a folder or a pattern cannot be expanded here, so a free text entry stays possible.
 */
export function useInstalledFiles(match: RegExp = /./): string[] {
  const { project } = useStudio();
  return useMemo(() => {
    const out: string[] = [];
    for (const f of project.files) {
      if (!f.source || /[*?]/.test(f.source) || !/\.[A-Za-z0-9]{1,6}$/.test(f.source)) continue;
      const name = f.source.split(/[\\/]/).pop()!;
      if (!match.test(name)) continue;
      const p = joinPath(normTarget(f.target), name);
      if (!out.includes(p)) out.push(p);
    }
    return out;
  }, [project.files, match]);
}

/** A `datalist` that suggests the given values. */
export function Suggestions({ id, values }: { id: string; values: readonly string[] }) {
  return (
    <datalist id={id}>
      {values.map((v) => (
        <option key={v} value={v} />
      ))}
    </datalist>
  );
}

/** A compact text box for a table cell: no visible label (the column header names it), committed like every field. */
export function CellInput({ path, label, ltr, placeholder, list, optional = true }: { path: readonly PathSegment[]; label: string; ltr?: boolean; placeholder?: string; list?: string; optional?: boolean }) {
  const store = useStore();
  const styles = useStyles();
  const d = useDraft(path, optional);
  return (
    <div className={styles.cell} data-path={pathKey(path)} onFocus={() => store.setActivePath([...path])}>
      <Input
        size="small"
        aria-label={label}
        className={ltr ? styles.mono : undefined}
        dir={ltr ? "ltr" : undefined}
        placeholder={placeholder}
        list={list}
        value={d.draft}
        onChange={(_, data) => d.onChange(data.value)}
        onBlur={d.onBlur}
        aria-invalid={d.message ? true : undefined}
        title={d.message}
      />
    </div>
  );
}

/** A compact choice bound to a scalar key, for a table cell. An empty value removes the key. */
export function CellSelect({ path, label, options, emptyLabel }: { path: readonly PathSegment[]; label: string; options: ReadonlyArray<{ value: string; label: string }>; emptyLabel?: string }) {
  const store = useStore();
  const { doc } = useStudio();
  const v = doc.get(path);
  const current = str(v);
  return (
    <div data-path={pathKey(path)} onFocus={() => store.setActivePath([...path])}>
      <Select
        size="small"
        aria-label={label}
        value={current}
        onChange={(_, data) => (data.value === "" ? store.setField([...path], "", { removeWhenEmpty: true }) : store.setField([...path], data.value))}
      >
        {emptyLabel !== undefined && <option value="">{emptyLabel}</option>}
        {current !== "" && !options.some((o) => o.value === current) && <option value={current}>{current}</option>}
        {options.map((o) => (
          <option key={o.value} value={o.value}>
            {o.label}
          </option>
        ))}
      </Select>
    </div>
  );
}

/** Joins the non-empty parts of a one line summary. */
export const joinSummary = (...parts: Array<string | undefined>): string => parts.filter((p) => p !== undefined && p !== "").join(" · ");
