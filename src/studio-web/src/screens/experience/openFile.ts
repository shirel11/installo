// "Open a file" has two sources (docs/ui-blocks.md, action `open`): a file from the installed files (a path relative to the install folder, finish screen only)
// and a file carried in the installer (`${asset:Name}`, any screen). This module tells them apart and finds a value that is neither.

/** Where the file comes from. */
export type FileSource = "installed" | "bundled";

/** A value that is exactly one asset reference. */
const ASSET = /^\$\{asset:([^}]+)\}$/;

/** The asset name when the whole value is one `${asset:Name}` reference. */
export function assetNameOf(value: string): string | undefined {
  return ASSET.exec(value.trim())?.[1];
}

/** The source a value says: a lone asset reference is carried, anything else (but empty) is an installed file. */
export function fileSourceOf(value: string): FileSource | undefined {
  const v = value.trim();
  if (v === "") return undefined;
  return assetNameOf(v) !== undefined ? "bundled" : "installed";
}

/** What is wrong with the value of an "Open a file" rule. */
export type OpenFileProblem = "unknownAsset" | "mixedAsset" | "notRelative";

/** A drive, a leading slash, a `..` step or a scheme: not a path inside the install folder. */
const NOT_RELATIVE = /^[A-Za-z]:|^[\\/]|(^|[\\/])\.\.([\\/]|$)|^[A-Za-z][A-Za-z0-9+.-]*:\/\//;

/**
 * The problem that keeps the file from opening, or `undefined`: an asset that does not exist, an asset reference mixed with other text,
 * or a path that is neither an installed file path nor an asset. An empty value is not a problem here (the field says it is required).
 */
export function openFileProblem(value: string, assets: readonly string[]): OpenFileProblem | undefined {
  const v = value.trim();
  if (v === "") return undefined;
  const name = assetNameOf(v);
  if (name !== undefined) return assets.includes(name) ? undefined : "unknownAsset";
  if (v.includes("${asset:")) return "mixedAsset";
  return NOT_RELATIVE.test(v) ? "notRelative" : undefined;
}

/** The names of the assets of the project, in document order. */
export function assetNames(raw: Record<string, unknown>): string[] {
  const a = raw.assets;
  return a !== null && typeof a === "object" && !Array.isArray(a) ? Object.keys(a) : [];
}

/** The reference to an asset as it is written in `open`. */
export const assetRef = (name: string): string => "${asset:" + name + "}";
