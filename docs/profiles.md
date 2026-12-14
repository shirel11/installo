# Build profiles and variables

One `installo.yaml` can build for several environments (dev, staging, prod) and take values from Git, such as the version from a release tag.

```yaml
variables:
  server: dev.example.com
  channel: dev

profiles:
  staging:
    server: staging.example.com
    channel: staging
  prod:
    server: example.com
    channel: stable

product:
  name: Acme
  manufacturer: Acme Ltd
  version: ${git.version}        # tag v1.2.3 gives 1.2.3
  upgradeCode: 11111111-2222-3333-4444-555555555555

properties:
  SERVER: ${server}
  BUILD_INFO: ${git.branch}@${git.shortCommit} (${channel})
```

```
installo build --profile prod
installo build --profile prod --var server=eu.example.com
```

## Syntax

- `${name}` works in any text value, anywhere in the file. Keys are never changed.
- `variables` and `profiles` are removed before the file is read, so they do not become part of the package.
- MSI formatting such as `[ProgramFilesFolder]` or `[SERVER]` is not touched.
- Write `$${` to get a literal `${`.
- Names use letters, digits, `_`, `-` and `.`, and start with a letter or `_`. The names `git.*` and `env:*` are reserved.
- A variable value can use other variables. A circle is an error (INS1134).

## Precedence

From lowest to highest:

1. `variables`
2. The selected profile (`--profile <name>`)
3. `--var name=value` (repeatable)

A profile or `--var` may also define a name that is not in `variables`. Declare every variable under `variables` anyway, with a default, so editors and `installo lint` without options know it.

## Built-in variables

| Variable | Value |
|---|---|
| `${git.tag}` | Nearest tag reachable from HEAD (`git describe --tags --abbrev=0`), for example `v1.2.3`. |
| `${git.version}` | The same tag without a leading `v`, for example `1.2.3`. Use it for `product.version`; the usual version rules still apply, so `1.2.3-beta` is rejected (INS1009). |
| `${git.commit}` | Full commit hash of HEAD. |
| `${git.shortCommit}` | First 7 characters of the commit hash. |
| `${git.branch}` | Current branch name (`HEAD` when detached). |
| `${env:NAME}` | Value of the environment variable `NAME`. Not set is an error (INS1136). |

Git is run in the folder of the YAML file, and only when a `git.*` variable is used. No Git, no repository or no tag is then an error (INS1132); a file that does not use them never needs Git.

## Where the options work

`--profile` and `--var` are accepted by every command that parses the YAML: `build`, `lint`, `outputs`, `sign` and `test`. In MSBuild use the properties `InstalloProfile` and `InstalloVariables` (`name=value` items separated by `;`); see [msbuild](msbuild.md).

## Editors (language server and Studio)

The language server and Studio never run Git while you type. In editor mode `${git.*}` resolve to fixed placeholders (`0.0.0`, `v0.0.0`, forty zeros, `0000000`, `local`) and an unset `${env:NAME}` is empty, so a document does not fill up with errors that only the real build can answer. Typos in variable names (INS1130) are still reported, so declare every variable under `variables`. A real build through `installo/build` resolves everything for real and accepts a `profile` parameter.

## Diagnostics

INS1130 to INS1136, see [diagnostics](diagnostics.md). All point at the line of the value that uses the variable.
