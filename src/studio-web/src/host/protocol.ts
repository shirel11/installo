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

/** A command the host owns because it touches files, dialogs or the host window. The host lists the ones it has in its `installo/hostState` notification. */
export type HostCommandName = "new" | "open" | "save" | "saveAs" | "close" | "undo" | "redo" | "diff" | "preview" | "restartServer" | "exit" | "autoSave" | "openRecent" | "clearRecent";

/** Params of the `installo/hostState` notification: what the host can do and its own settings. A host that never sends it gets no file commands in the command bar. */
export interface HostState {
  commands: HostCommandName[];
  autoSave: boolean;
  /** Full paths of the recent projects, newest first. */
  recent: string[];
}

export type HostToWeb =
  | { type: "init"; text: string; version: number; uri: string; theme: HostTheme; locale: Locale; readOnly: boolean; startProject?: string }
  | { type: "textChanged"; text: string; version: number }
  | { type: "editsResult"; version: number; applied: boolean }
  | { type: "flush"; id: number | string }
  | { type: "theme"; theme: HostTheme }
  | { type: "rpcResult"; id: number | string; result?: unknown; error?: RpcError }
  | { type: "notification"; method: string; params: unknown };

export type WebToHost =
  | { type: "ready" }
  | { type: "applyEdits"; version: number; edits: TextEdit[] }
  | { type: "rpc"; id: number | string; method: string; params?: unknown }
  | { type: "cancelRpc"; id: number | string }
  | { type: "flushed"; id: number | string }
  | { type: "openFile"; path: string }
  | { type: "pickFiles"; id: number | string; kind: "file" | "folder"; multiple: boolean; accept?: string[] }
  | { type: "revealText"; offset: number }
  | { type: "hostCommand"; action: HostCommandName; path?: string; value?: boolean }
  | { type: "log"; level: "debug" | "info" | "warn" | "error"; message: string };

/** JSON-RPC "method not found": the host has no language server. */
export const METHOD_NOT_FOUND = -32601;

/** JSON-RPC "request cancelled": the answer to a request the user cancelled. */
export const REQUEST_CANCELLED = -32800;

/** A low-level channel to the host (a webview, WebView2 or the in-browser dev host). */
export interface HostTransport {
  send(message: WebToHost): void;
  /** Registers a listener for host messages. Returns an unsubscribe function. */
  subscribe(listener: (message: HostToWeb) => void): () => void;
}
