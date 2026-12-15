// Choices for the target and the account of a permission, built from the project itself plus common system places.
import { useMemo } from "react";
import type { ReferenceGroup, ReferenceItem } from "../../state/references";
import { useStudio, useT } from "../../state/context";
import { useResolved } from "../content/useResolved";
import { useInstalledFiles, str } from "./kit";
import type { TargetKind } from "./permissionsModel";

const item = (name: string, insert: string, description: string, value?: string): ReferenceItem => ({ name, insert, kind: "target", type: "path", description, value: value ?? null });

/** Every folder and file of the install folder, relative to it with forward slashes, folders first. */
export function installPaths(files: readonly string[]): { folders: string[]; files: string[] } {
  const folders = new Set<string>();
  for (const f of files) {
    const parts = f.split("/").filter(Boolean);
    for (let i = 1; i < parts.length; i++) folders.add(parts.slice(0, i).join("/"));
  }
  return { folders: [...folders].sort((a, b) => a.localeCompare(b)), files: [...files].sort((a, b) => a.localeCompare(b)) };
}

/** Registry keys the project writes, as `HKLM\Software\Acme`, without duplicates. */
export function projectRegistryKeys(registry: unknown): string[] {
  const out: string[] = [];
  for (const it of Array.isArray(registry) ? registry : []) {
    if (!it || typeof it !== "object") continue;
    const r = it as Record<string, unknown>;
    const full = `${str(r.root)}\\${str(r.key)}`.replace(/\\+$/, "");
    if (str(r.root) !== "" && str(r.key) !== "" && !out.includes(full)) out.push(full);
  }
  return out;
}

/** The choices for the target of a permission of `kind`. */
export function useTargetChoices(kind: TargetKind): ReferenceGroup[] {
  const t = useT();
  const { project } = useStudio();
  const resolved = useResolved(project.files);
  const single = useInstalledFiles();
  return useMemo(() => {
    if (kind === "service") {
      const names = (Array.isArray(project.raw.services) ? project.raw.services : []).map((s) => str((s as Record<string, unknown>)?.name)).filter((n) => n !== "");
      return names.length === 0 ? [] : [{ id: "pick-services", title: t("pick.target.group.services"), items: names.map((n) => ({ ...item(n, n, "", undefined), kind: "service", type: "service", description: t("pick.target.group.services") })) }];
    }
    if (kind === "registry") {
      const keys = projectRegistryKeys(project.raw.registry);
      const common = [
        item("HKLM\\SOFTWARE", "HKLM\\SOFTWARE", t("pick.target.hklmSoftware")),
        item("HKCU\\SOFTWARE", "HKCU\\SOFTWARE", t("pick.target.hkcuSoftware")),
      ].filter((c) => !keys.includes(c.insert));
      const first = keys.map((k) => item(k, k, t("pick.target.group.registry")));
      return [
        ...(first.length > 0 ? [{ id: "pick-registry", title: t("pick.target.group.registry"), items: first }] : []),
        { id: "pick-system", title: t("pick.target.group.system"), items: common },
      ];
    }
    const rel = resolved.state === "ok" ? resolved.entries.map((e) => e.path) : single;
    const { folders, files } = installPaths(rel);
    const items: ReferenceItem[] = [
      ...folders.slice(0, 100).map((f) => item(f, f, t("pick.target.group.files"))),
      ...files.slice(0, 100).map((f) => item(f, f, t("pick.target.group.files"))),
    ];
    return [
      { id: "pick-project", title: t("pick.target.group.project"), items: [item("[INSTALLDIR]", "[INSTALLDIR]", t("pick.target.installDir"))] },
      ...(items.length > 0 ? [{ id: "pick-files", title: t("pick.target.group.files"), items }] : []),
      {
        id: "pick-system",
        title: t("pick.target.group.system"),
        items: [
          item("[CommonAppDataFolder]", "[CommonAppDataFolder]", t("pick.target.programData")),
          item("[LocalAppDataFolder]", "[LocalAppDataFolder]", t("pick.target.localAppData")),
          item("[AppDataFolder]", "[AppDataFolder]", t("pick.target.appData")),
          item("[TempFolder]", "[TempFolder]", t("pick.target.temp")),
          item("[ProgramFiles64Folder]", "[ProgramFiles64Folder]", t("pick.target.programFiles")),
        ],
      },
    ];
  }, [kind, project.raw.services, project.raw.registry, resolved, single, t]);
}

/** Accounts a service of the project runs as (a name other than the well known ones), for the account picker. */
export function useServiceAccounts(): ReferenceGroup[] {
  const t = useT();
  const { project } = useStudio();
  return useMemo(() => {
    const known = new Set(["localsystem", "system", "localservice", "networkservice", ""]);
    const out: ReferenceItem[] = [];
    for (const s of Array.isArray(project.raw.services) ? project.raw.services : []) {
      const r = (s ?? {}) as Record<string, unknown>;
      const acct = typeof r.account === "string" ? r.account : typeof (r.account as Record<string, unknown> | undefined)?.user === "string" ? String((r.account as Record<string, unknown>).user) : "";
      if (acct && !known.has(acct.toLowerCase()) && !out.some((o) => o.insert === acct)) out.push({ name: acct, insert: acct, kind: "account", type: "account", description: t("pick.account.service", { name: str(r.name) }), value: null });
    }
    return out.length === 0 ? [] : [{ id: "pick-service-accounts", title: t("pick.account.label"), items: out }];
  }, [project.raw.services, t]);
}
