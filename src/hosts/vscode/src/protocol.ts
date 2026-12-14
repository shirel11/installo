/** Messages from the web UI to the host (see docs/studio-host-protocol.md). */
export type WebMessage =
  | { type: "ready" }
  | { type: "applyEdits"; version: number; edits: TextEditSpec[] }
  | { type: "rpc"; id: number | string; method: string; params?: unknown }
  | { type: "openFile"; path: string }
  | { type: "pickFiles"; id: number | string; kind: "file" | "folder"; multiple?: boolean }
  | { type: "revealText"; offset: number }
  | { type: "log"; level: string; message: string };

/** One edit of an `applyEdits` message: UTF-16 offsets into the text of the stated version. */
export interface TextEditSpec {
  offset: number;
  length: number;
  text: string;
}

/** Protocol version of `installo serve` this client speaks (src/Installo.Server/PROTOCOL.md). */
export const serverProtocolVersion = "1.0";

/** JSON-RPC error code answered when no language server is available. */
export const methodNotFound = -32601;

const isObject = (v: unknown): v is Record<string, unknown> => typeof v === "object" && v !== null;
const isId = (v: unknown): v is number | string => typeof v === "number" || typeof v === "string";

/** Validates an untrusted message from the webview. Returns undefined when it is not a known message. */
export function parseWebMessage(raw: unknown): WebMessage | undefined {
  if (!isObject(raw) || typeof raw.type !== "string") {
    return undefined;
  }
  switch (raw.type) {
    case "ready":
      return { type: "ready" };
    case "applyEdits": {
      if (typeof raw.version !== "number" || !Array.isArray(raw.edits)) {
        return undefined;
      }
      const edits: TextEditSpec[] = [];
      for (const e of raw.edits) {
        if (!isObject(e) || !Number.isInteger(e.offset) || !Number.isInteger(e.length) || typeof e.text !== "string") {
          return undefined;
        }
        edits.push({ offset: e.offset as number, length: e.length as number, text: e.text });
      }
      return { type: "applyEdits", version: raw.version, edits };
    }
    case "rpc":
      return isId(raw.id) && typeof raw.method === "string"
        ? { type: "rpc", id: raw.id, method: raw.method, params: raw.params }
        : undefined;
    case "openFile":
      return typeof raw.path === "string" ? { type: "openFile", path: raw.path } : undefined;
    case "pickFiles":
      return isId(raw.id) && (raw.kind === "file" || raw.kind === "folder")
        ? { type: "pickFiles", id: raw.id, kind: raw.kind, multiple: raw.multiple === true }
        : undefined;
    case "revealText":
      return Number.isInteger(raw.offset) ? { type: "revealText", offset: raw.offset as number } : undefined;
    case "log":
      return typeof raw.message === "string"
        ? { type: "log", level: typeof raw.level === "string" ? raw.level : "info", message: raw.message }
        : undefined;
    default:
      return undefined;
  }
}
