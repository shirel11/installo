# Installo for VS Code

Editing support for `installo.yaml` (the Installo MSI authoring tool), plus the Installo Studio visual editor.

## Features

- Diagnostics, hover, completion and outline for `installo.yaml` and `*.installo.yaml`, from `installo serve`.
- Installo Studio: a visual editor (right click the file, "Open with Installo Studio", or the toolbar button). The text editor stays the default.
- Commands (palette, category Installo): Build, Validate MSI, Diff against baseline, Test in Sandbox, Preview installer page, New Installo project, Restart language server.
- A task provider (`type: installo`, `task: build`) and the `$installo` problem matcher.
- With the Red Hat YAML extension installed, the JSON schema is applied to the file as well.

## Finding the server

1. The `installo.serverPath` setting (an `installo.exe`, or an `installo.dll` that is run with `dotnet`).
2. `installo` on PATH (`dotnet tool install -g Installo.Cli`).
3. When the extension itself runs from the Installo repository (F5, tests): `src/Installo.Cli/bin/Debug/net10.0-windows/installo.dll` (run `dotnet build src/Installo.Cli`).

A build inside the opened workspace is never run, because any repository could plant one. Developers of Installo can allow it with the environment variable `INSTALLO_DEV_SERVER=1`. `installo.serverPath` is a user setting for the same reason: workspace settings cannot set it.

## Development

```
npm ci
npm run compile      # typecheck, copy generated/ assets, bundle
npm test             # unit tests + integration tests in a downloaded VS Code
npx vsce package
```

`npm run copy-assets` copies `src/studio-web/dist` and the JSON schema into `generated/`. Without the web build the editor shows a placeholder page.
