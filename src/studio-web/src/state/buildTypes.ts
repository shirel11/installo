// Shapes of what the server returns for builds and diagnostics (see src/Installo.Server/PROTOCOL.md). Every field is optional: a host may send less.

/** The diagnostic object of the server protocol. */
export interface ServerDiagnostic {
  code?: string;
  severity?: "error" | "warning" | "info" | string;
  message?: string;
  file?: string;
  line?: number;
  column?: number;
  /** Zero-based UTF-16 LSP range, present when the server knew the text. */
  range?: { start: { line: number; character: number }; end?: { line: number; character: number } };
  href?: string;
}

/** Result of `installo/build`. */
export interface BuildResult {
  success: boolean;
  msiPath?: string | null;
  bundlePath?: string | null;
  upgradeReportPath?: string | null;
  outputs?: string[];
  diagnostics?: ServerDiagnostic[];
}

/** What the last finished build left behind. It survives dismissing the status strip. */
export interface LastBuild {
  finishedAt: number;
  durationMs: number;
  success: boolean;
  msiPath?: string;
  bundlePath?: string;
  upgradeReportPath?: string;
  outputs: string[];
  diagnostics: ServerDiagnostic[];
  /** The steps that were reported, in order. */
  steps: string[];
  /** Set when the call itself failed (no result from the server). */
  error?: string;
  /** The text of the document when the build started: the diagnostics describe that text and are dropped from the Problems list once it changes. */
  text: string;
  /** The build profile that was used (undefined: the default values). */
  profile?: string;
}
