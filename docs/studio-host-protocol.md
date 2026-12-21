# Installo Studio host protocol

The Studio web UI (`src/studio-web`) runs inside a host: a VS Code webview, a Visual Studio WebView2 tool window or the standalone desktop shell. The web UI never touches the disk or spawns processes. Everything goes through this message contract, sent with `postMessage` as JSON objects with a `type` field.

The YAML document owned by the host is the single source of truth. The web UI edits it only by sending minimal text edits, so comments, ordering and formatting survive, and undo stays the host's.

## Host to web

| type | fields | when |
|---|---|---|
| `init` | `text`, `version` (number), `uri`, `theme`, `locale` (`en`, `he`), `readOnly` (bool) | once, after the web UI sent `ready` |
| `textChanged` | `text`, `version` | the document changed outside the web UI (typing in a text editor, git checkout, undo) |
| `theme` | `theme` | the IDE theme changed |
| `rpcResult` | `id`, `result` or `error` (`{ code, message }`) | answer to an `rpc` message |
| `notification` | `method`, `params` | a server notification, for example `textDocument/publishDiagnostics` or `installo/progress` |

A host that owns files and dialogs (the desktop app) announces itself with the notification `installo/hostState`, params `{ commands: string[], autoSave: boolean, recent: string[] }`, sent after `init` and whenever the recent list or the auto save setting changes. A host that never sends it (VS Code, Visual Studio) gets no file commands in the command bar; the IDE owns the files there.

`theme` is `{ kind: "light" | "dark" | "highContrast", vars: { "--installo-bg": "#1e1e1e", ... } }`. Missing variables fall back to the web UI defaults.

## Web to host

| type | fields | meaning |
|---|---|---|
| `ready` | | the web UI loaded and listens |
| `applyEdits` | `version`, `edits`: `[{ offset, length, text }]` | apply these edits (UTF-16 offsets into the text of `version`) as one undo step; the host answers with `textChanged`. If `version` is stale the host ignores the message and sends `textChanged` with the current text |
| `rpc` | `id`, `method`, `params` | forward to `installo serve` (any LSP or `installo/*` method from `src/Installo.Server/PROTOCOL.md`); the host injects the document `uri` when `params.uri` is missing |
| `openFile` | `path` (relative to the YAML folder) | open a file in the IDE |
| `pickFiles` | `id`, `kind` (`file`, `folder`), `multiple`, `accept?` (file extensions without the dot, for example `["png","ico"]`; a host that cannot filter offers all files) | show a native picker; answered with `rpcResult` whose `result` is a list of paths relative to the YAML folder |
| `revealText` | `offset` | show the YAML text editor at this offset |
| `log` | `level`, `message` | write to the host's output channel |
| `hostCommand` | `action`, optional `path`, `value` | run a command the host owns: `new`, `open`, `save`, `saveAs`, `close`, `undo`, `redo`, `diff`, `preview`, `restartServer`, `exit`, `autoSave` (`value` is the new setting), `openRecent` (`path` must be in the recent list), `clearRecent`. The web UI shows these commands in its command bar only for the ones the host announced |

## Rules

- Offsets are UTF-16 code units, the same as JavaScript string indices and LSP positions.
- The web UI keeps the last `version` it saw and never sends edits computed against an older text.
- A host without a language server answers every `rpc` with error code `-32601`; the web UI must stay usable (read-only views, local YAML validation).
