// What the Install steps page and the Checks section of a field read from the project, in one place.
import { useMemo } from "react";
import { seedLanguage } from "../../designer/seed";
import { makeT, type StringKey, type TFunction } from "../../i18n";
import type { ReferenceGroup } from "../../state/references";
import { useStudio, useT } from "../../state/context";
import { readPages } from "../experience/flow";
import type { SeedContext } from "./edits";
import { CHECK_SCREENS, getIn, idCounts, readChecks, readPageFields, readSteps, type CheckContext, type CheckItem, type PathField, type StepItem } from "./model";

export interface FieldChecks {
  field: PathField;
  items: CheckItem[];
}

export interface StepsData {
  raw: Record<string, unknown>;
  steps: StepItem[];
  topChecks: CheckItem[];
  /** Every field of every custom page with its own `checks:` list. */
  fieldChecks: FieldChecks[];
  fields: PathField[];
  ids: ReadonlyMap<string, number>;
  seed: SeedContext;
  /** The `${asset:Name}` of every `.ps1` of the project. */
  scripts: { name: string; insert: string; path: string }[];
  checkContext: (fieldType?: PathField["type"]) => CheckContext;
}

const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);

/** The `.ps1` assets of the project. */
export function scriptAssets(raw: Record<string, unknown>): { name: string; insert: string; path: string }[] {
  const assets = isObj(raw.assets) ? raw.assets : {};
  const out: { name: string; insert: string; path: string }[] = [];
  for (const [name, v] of Object.entries(assets)) {
    const path = typeof v === "string" ? v : isObj(v) && typeof v.path === "string" ? v.path : "";
    if (/\.ps1$/i.test(path)) out.push({ name, insert: "${asset:" + name + "}", path });
  }
  return out;
}

/** Texts written into the project are in the language of the project, not of the Studio (see designer/seed.ts). */
export function useSeedT(): TFunction {
  const { doc, locale } = useStudio();
  return useMemo(() => {
    const culture = seedLanguage((p) => doc.get(p as never), locale);
    return makeT(culture.toLowerCase().split("-")[0] === "he" ? "he" : "en");
  }, [doc, locale]);
}

export function useStepsData(): StepsData {
  const { project } = useStudio();
  const seedT = useSeedT();
  const raw = project.raw;
  return useMemo(() => {
    const steps = readSteps(raw);
    const topChecks = readChecks(raw.checks);
    const fields = readPageFields(raw);
    const fieldChecks = fields.map((field) => ({ field, items: readChecks(getIn(raw, [...field.path, "checks"])) }));
    const ids = idCounts(steps, [topChecks, ...fieldChecks.map((f) => f.items)]);
    const scripts = scriptAssets(raw);
    const firstFolder = fields.find((f) => f.type === "path");
    const seed: SeedContext = {
      message: (kind) => seedT(`steps.seed.check.${kind}` as StringKey),
      folderRef: firstFolder ? `[${firstFolder.id}]` : undefined,
      script: scripts[0]?.insert,
    };
    const screens = [...CHECK_SCREENS, ...readPages(raw).map((p) => p.id)];
    const checkContext = (fieldType?: PathField["type"]): CheckContext => ({ fieldType, fields, ids, screens, scripts: scripts.map((s) => s.insert) });
    return { raw, steps, topChecks, fieldChecks, fields, ids, seed, scripts, checkContext };
  }, [raw, seedT]);
}

/** The "Folders" choices of a path input: the install folder and every folder question of the project. Choosing one keeps the rest of the path. */
export function folderChoices(fields: readonly PathField[], t: TFunction): ReferenceGroup[] {
  const items = [
    { name: "INSTALLDIR", insert: "[INSTALLDIR]", kind: "choice", type: "path", mode: "root" as const, description: t("steps.place.installDir"), value: null },
    ...fields
      .filter((f) => f.type === "path")
      .map((f) => ({ name: f.id, insert: `[${f.id}]`, kind: "choice", type: "path", mode: "root" as const, description: t("steps.place.chosenFolder", { name: f.id }), value: f.label || null })),
  ];
  return [{ id: "steps-folders", title: t("steps.f.folders"), items }];
}
