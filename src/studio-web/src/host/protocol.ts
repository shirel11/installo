// Message contract between the Studio web UI and its host.
// Mirrors docs/studio-host-protocol.md. Do not change it here without changing the document.

/** A text edit in UTF-16 code units against the text of a given version. */
export interface TextEdit {
  offset: number;
  length: number;
  text: string;
}

export type ThemeKind = "light" | "dark" | "highContrast";

export interface HostTheme {
  kind: ThemeKind;
  /** Values for `--installo-*` CSS variables. Missing ones fall back to the defaults. */
  vars: Record<string, string>;
}

export type Locale = "en" | "he";

export interface RpcError {
  code: number;
  message: string;
  data?: unknown;
}

export type HostToWeb =
  | { type: "init"; text: string; version: number; uri: string; theme: HostTheme; locale: Locale; readOnly: boolean }
  | { type: "textChanged"; text: string; version: number }
  | { type: "theme"; theme: HostTheme }
  | { type: "rpcResult"; id: number | string; result?: unknown; error?: RpcError }
  | { type: "notification"; method: string; params: unknown };

export type WebToHost =
  | { type: "ready" }
  | { type: "applyEdits"; version: number; edits: TextEdit[] }
  | { type: "rpc"; id: number | string; method: string; params?: unknown }
  | { type: "openFile"; path: string }
  | { type: "pickFiles"; id: number | string; kind: "file" | "folder"; multiple: boolean }
  | { type: "revealText"; offset: number }
  | { type: "log"; level: "debug" | "info" | "warn" | "error"; message: string };

/** JSON-RPC "method not found": the host has no language server. */
export const METHOD_NOT_FOUND = -32601;

/** A low-level channel to the host (a webview, WebView2 or the in-browser dev host). */
export interface HostTransport {
  send(message: WebToHost): void;
  /** Registers a listener for host messages. Returns an unsubscribe function. */
  subscribe(listener: (message: HostToWeb) => void): () => void;
}
