import type { TFunction } from "../i18n";

/** The special version that means "read it from the main program when you build". */
export const FROM_ASSEMBLY = "from-assembly";

/** What the version badge says and what its tooltip explains, in words a person understands. Empty version: nothing to show. */
export function versionBadge(version: string | undefined, t: TFunction): { label: string; tip: string } | undefined {
  const v = (version ?? "").trim();
  if (v === "") return undefined;
  if (v.toLowerCase() === FROM_ASSEMBLY) return { label: t("bar.versionFromProgram"), tip: t("bar.versionFromProgramTip") };
  return { label: t("bar.version", { value: v }), tip: t("bar.versionTip") };
}
