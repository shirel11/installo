/** Results of the `installo/*` rpc methods that read project files and folders. */

export type AppKind = "desktop" | "console" | "service" | "aspnet" | "worker" | "library";

/** One project found by `installo/inspectProject`. Paths are relative to the YAML folder, with forward slashes. */
export interface InspectedProject {
  path: string;
  name: string;
  assemblyName: string | null;
  outputType: "exe" | "winexe" | "library";
  appKind: AppKind;
  product: string | null;
  company: string | null;
  version: string | null;
  description: string | null;
  icon: string | null;
  targetFramework: string | null;
  runtimeIdentifier: string | null;
  selfContained: boolean | null;
  /** Ends with a slash. */
  publishDir: string | null;
  publishDirExists: boolean;
  exeName: string | null;
}

/** Result of `installo/inspectProject` `{ uri?, path }`. */
export interface InspectProjectResult {
  kind: "solution" | "project";
  /** Index into `projects` of the main application project. */
  main: number;
  projects: InspectedProject[];
}

export interface ScannedExecutable {
  path: string;
  productName: string | null;
  companyName: string | null;
  fileDescription: string | null;
  fileVersion: string | null;
  hasIcon: boolean;
}

/** Result of `installo/scanFolder` `{ uri?, folder }`. */
export interface ScanFolderResult {
  exists: boolean;
  fileCount: number;
  totalBytes: number;
  executables: ScannedExecutable[];
  icons: string[];
}

/** Result of `installo/resolveFiles` `{ uri?, source, exclude? }`. */
export interface ResolveFilesResult {
  files: Array<{ path: string; size: number }>;
  total: number;
}

/** Params of `installo/tryUi` `{ mode, language, theme }`: starts the real installer window on the open project, so the pages, the rules and the flow can be tried before an MSI is built. Nothing is installed. */
export interface TryUiParams {
  /** `install` is a first install; `upgrade` makes the window behave as an upgrade (an older version found, the upgrade flow). */
  mode: "install" | "upgrade";
  /** A language of the project (a culture name such as `en` or `he`). */
  language: string;
  theme: "light" | "dark";
}
