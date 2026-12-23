# Installo Studio host protocol

The Studio web UI (`src/studio-web`) runs inside a host: a VS Code webview, a Visual Studio WebView2 tool window or the standalone desktop shell. The web UI never touches the disk or spawns processes. Everything goes through this message contract, sent with `postMessage` as JSON objects with a `type` field.

The YAML document owned by the host is the single source of truth. The web UI edits it only by sending minimal text edits, so comments, ordering and formatting survive, and undo stays the host's.

## Host to web

| type | fields | when |
|---|---|---|
| `init` | `text`, `version` (number), `uri`, `theme`, `locale` (`en`, `he`), `readOnly` (bool), optional `startProject` (a `.sln`, `.slnx` or project file relative to the YAML folder: when the document has no project yet, the start screen opens the onboarding wizard on it) | after the web UI sent `ready`, and again when the document got another `uri` (Save As in the desktop app). When the text is the one the web UI already shows, it only takes over `uri`, `version`, `theme` and `readOnly`, and the user stays on the same screen; any other text opens as a new document |
| `textChanged` | `text`, `version` | the document changed outside the web UI (typing in a text editor, git checkout, undo) |
| `editsResult` | `version` (copied from the `applyEdits` it answers), `applied` (bool) | once for every `applyEdits`, after the `textChanged` that shows the outcome. `applied` is false when nothing was changed because the version is stale, an offset is invalid or the document refused the edit |
| `flush` | `id` | the host is about to save: write what the user typed in the last moment (fields write after a short pause). Answered with `flushed` |
| `theme` | `theme` | the IDE theme changed |
| `rpcResult` | `id`, `result` or `error` (`{ code, message, data? }`, `data` as the server sent it) | answer to an `rpc` message |
| `notification` | `method`, `params` | a server notification, for example `textDocument/publishDiagnostics` or `installo/progress` |

A host that owns files and dialogs (the desktop app) announces itself with the notification `installo/hostState`, params `{ commands: string[], autoSave: boolean, recent: string[] }`, sent after `init` and whenever the recent list or the auto save setting changes. A host that never sends it (VS Code, Visual Studio) gets no file commands in the command bar; the IDE owns the files there.

`theme` is `{ kind: "light" | "dark" | "highContrast", vars: { "--installo-bg": "#1e1e1e", ... } }`. Missing variables fall back to the web UI defaults.

## Web to host

| type | fields | meaning |
|---|---|---|
| `ready` | | the web UI loaded and listens |
| `applyEdits` | `version`, `edits`: `[{ offset, length, text }]` | apply these edits (UTF-16 offsets into the text of `version`) as one undo step; the host answers with `textChanged` and then `editsResult`. If `version` is stale the host changes nothing and sends `textChanged` with the current text, then `editsResult` with `applied: false` |
| `rpc` | `id`, `method`, `params` | forward to `installo serve` (any LSP or `installo/*` method from `src/Installo.Server/PROTOCOL.md`); the host injects the document `uri` when `params.uri` is missing |
| `cancelRpc` | `id` (of an `rpc`) | cancel that request; the host sends `$/cancelRequest` to the server. The `rpc` is still answered once: with error code `-32800`, or with its result when it was already done. An unknown `id` is ignored |
| `flushed` | `id` (of the `flush`) | everything the user typed is in the document. The host waits for it at most one second and then saves anyway |
| `openFile` | `path` (relative to the YAML folder) | open a file in the IDE |
| `pickFiles` | `id`, `kind` (`file`, `folder`), `multiple`, `accept?` (file extensions without the dot, for example `["png","ico"]`; a host that cannot filter offers all files) | show a native picker; answered with `rpcResult` whose `result` is a list of paths relative to the YAML folder |
| `revealText` | `offset` | show the YAML text editor at this offset. Not sent to a host that announced `installo/hostState`: it has no text editor, so the web UI shows the place in its own YAML view, where the text can be edited too |
| `log` | `level`, `message` | write to the host's output channel |
| `hostCommand` | `action`, optional `path`, `value` | run a command the host owns: `new`, `open`, `save`, `saveAs`, `close`, `undo`, `redo`, `diff`, `preview`, `restartServer`, `exit`, `autoSave` (`value` is the new setting), `openRecent` (`path` must be in the recent list), `clearRecent`. The web UI shows these commands in its command bar only for the ones the host announced |

## Rules

- Offsets are UTF-16 code units, the same as JavaScript string indices and LSP positions.
- The web UI keeps the last `version` it saw and never sends edits computed against an older text.
- The host handles `applyEdits` messages one at a time, in order, and checks `version` when it is the message's turn. So when the web UI sends an edit again because no answer came, at most one of the copies is applied.
- The web UI keeps an edit until `editsResult` (or a `textChanged` with exactly the expected text) confirms it. A refused edit, or one with no answer after 3 seconds, is computed again on the current text and sent again, 3 attempts in all; then the user is told it was not applied. Answers come in the order of the messages; a late `editsResult` for an edit that is already settled or given up is ignored.
- A host without a language server answers every `rpc` with error code `-32601`; the web UI must stay usable (read-only views, local YAML validation).
