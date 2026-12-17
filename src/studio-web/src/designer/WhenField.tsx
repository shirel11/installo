// The condition builder bound to a `when` key of the document: the same row every raw `when` text box had (label, "?" help, focus tracking).
import { useContext, useMemo } from "react";
import { HelpButton, pathKey } from "../components/fields";
import type { PathSegment } from "../doc/yamlDoc";
import type { StringKey } from "../i18n";
import { useStore, useStudio, useT } from "../state/context";
import { ConditionBuilder } from "./ConditionBuilder";
import { conditionFields } from "./conditionFields";
import { ControllerContext } from "./useController";

/** The id of a custom page, or the name of a standard screen, that the designer is editing (undefined outside the designer). */
export function useCurrentScreen(): string | undefined {
  const ctl = useContext(ControllerContext);
  if (!ctl) return undefined;
  return ctl.target.kind === "page" ? ctl.target.page.id : ctl.target.name;
}

/** The fields of the project for a condition, with the screen of the designer first. */
export function useConditionFields() {
  const t = useT();
  const { project } = useStudio();
  return useMemo(() => conditionFields(project.raw, (name) => t(`experience.page.${name}` as StringKey)), [project.raw, t]);
}

/** A condition builder that reads and writes the scalar at `path` (an empty condition removes the key). */
export function WhenField({ path, label, helpKey, hint }: { path: readonly PathSegment[]; label: string; helpKey?: StringKey; hint?: string }) {
  const store = useStore();
  const { doc } = useStudio();
  const fields = useConditionFields();
  const current = useCurrentScreen();
  const v = doc.get(path);
  return (
    <div data-path={pathKey(path)} onFocus={() => store.setActivePath([...path])}>
      <ConditionBuilder
        value={typeof v === "string" ? v : undefined}
        onChange={(next) => store.setField([...path], next ?? "", { removeWhenEmpty: true })}
        fields={fields}
        currentScreen={current}
        label={label}
        hint={hint}
        help={<HelpButton path={path} helpKey={helpKey} label={label} />}
      />
    </div>
  );
}
