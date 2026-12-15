import { useStore, useStudio, useT } from "../../state/context";
import type { PathSegment } from "../../doc/yamlDoc";
import { FieldShell } from "../../components/fields";
import { Select } from "@fluentui/react-components";
import { flattenParts, partName, readParts } from "./optionalParts";

/** Picks which optional part owns an item. Only parts that are defined can be chosen, never free text. Hidden when there are no parts. */
export function FeatureSelect({ path, label }: { path: readonly PathSegment[]; label?: string }) {
  const { project, doc } = useStudio();
  const store = useStore();
  const t = useT();
  const parts = flattenParts(readParts(project.raw));
  const v = doc.get(path);
  const main = parts[0];
  const current = typeof v === "string" && v !== main?.id ? v : "";
  if (parts.length === 0 && current === "") return null;
  return (
    <FieldShell path={path} label={label ?? t("parts.belongsTo")} helpKey="help.parts.belongsTo">
      <Select value={current} onChange={(_, d) => store.setField([...path], d.value, { removeWhenEmpty: true })}>
        <option value="">{main ? t("parts.mainOption", { name: partName(main) }) : t("parts.mainDefault")}</option>
        {current !== "" && !parts.some((p) => p.id === current) && <option value={current}>{current}</option>}
        {parts.slice(1).map((p) => (
          <option key={p.id} value={p.id}>
            {"\u00A0\u00A0".repeat(p.depth)}
            {partName(p)}
          </option>
        ))}
      </Select>
    </FieldShell>
  );
}
