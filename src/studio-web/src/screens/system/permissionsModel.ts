// The permissions table: one row per account of a permission item, with a simple access level instead of right names.

export type TargetKind = "path" | "registry" | "service";
export type Level = "read" | "modify" | "full" | "start-stop";

export const TARGET_KINDS: readonly TargetKind[] = ["path", "registry", "service"];

/** The levels that fit a target. A service has no "read" or "modify". */
export const levelsFor = (kind: TargetKind): readonly Level[] => (kind === "service" ? ["start-stop", "full"] : ["read", "modify", "full"]);

/** Well known accounts offered as suggestions. */
export const KNOWN_ACCOUNTS: readonly string[] = ["Users", "Authenticated Users", "Everyone", "Administrators", "SYSTEM", "LocalService", "NetworkService"];

/** The target kind a permission item uses (the key that is present), `path` when none is. */
export function kindOf(item: Record<string, unknown>): TargetKind {
  return TARGET_KINDS.find((k) => k in item) ?? "path";
}

/** The level a grant value stands for, or undefined when it is a detailed right or a list of rights (shown as "Custom"). */
export function levelOf(value: unknown): Level | undefined {
  const one = Array.isArray(value) && value.length === 1 ? value[0] : value;
  if (typeof one !== "string") return undefined;
  const v = one.toLowerCase();
  return v === "read" || v === "modify" || v === "full" || v === "start-stop" ? v : undefined;
}

/** One row of the table. */
export interface PermRow {
  /** Index of the permission item. */
  item: number;
  kind: TargetKind;
  target: string;
  account: string;
  value: unknown;
  /** True for the first row of an item: it shows the target. */
  first: boolean;
}

const text = (v: unknown): string => (typeof v === "string" ? v : typeof v === "number" || typeof v === "boolean" ? String(v) : "");

/** Flattens the permission items into table rows. An item with only SDDL has no rows (it is edited under More options). */
export function permissionRows(items: ReadonlyArray<Record<string, unknown>>): PermRow[] {
  const rows: PermRow[] = [];
  items.forEach((it, item) => {
    const grant = it.grant;
    const kind = kindOf(it);
    const target = text(it[kind]);
    const accounts = grant !== null && typeof grant === "object" && !Array.isArray(grant) ? Object.entries(grant as Record<string, unknown>) : [];
    accounts.forEach(([account, value], n) => rows.push({ item, kind, target, account, value, first: n === 0 }));
    // An item with a target but no account yet still gets a row so that the target can be edited.
    if (accounts.length === 0 && !("sddl" in it)) rows.push({ item, kind, target, account: "", value: undefined, first: true });
  });
  return rows;
}
