# Installer screens and pages

Full detail: `docs/ui-blocks.md` and the `ui`, `screen`, `block`, `page`, `pageField`, `check`, `screenAction` sections of `docs/yaml-reference.md`. Show the result without installing: `installo try <folder>` (`--mode upgrade`, `--language he`).

## The wizard

Standard screens, in order: `welcome`, `license` (only with `product.license`), `folder`, `features` (only with selectable features), your `pages` (between folder and ready), `ready`, `progress`, `finish`. Plus `maint` (change, repair, remove), `fail` and `cancel`.

```yaml
ui:
  style: modern                  # modern (default), classic, none
  logo: assets/logo.png
  accent: "#0F6CBD"
  languages: [en, he]            # first is the default; the UI follows the Windows display language
  launchAfterInstall:
    path: Contoso.exe
    checked: true
```

`style: none` shows only a progress bar: right for products deployed by IT. A silent install (`/qn`) never shows screens, in any style.

## Design rules

- Ask only what the product cannot work without. Everything else gets a default or is set later in the app.
- Every field `id` is a public property: UPPER_CASE, unique across all pages. The same name is the silent install parameter.
- Give every field a `default` or `required: true`, so a silent install works and the wizard never stops on an empty value.
- Group related fields on one page; use `when` to show a field only when it matters.
- Validate where the user types (field `checks`, a test button), not only at the end.
- Passwords: `type: password`. Their value is never written to the YAML and never has a default.

## Custom pages with fields

```yaml
pages:
  - id: Server
    title: Server settings
    description: Where the service listens and which database it uses.
    fields:
      - id: SERVICE_PORT
        label: Port
        type: port
        default: 5000
        required: true
        checks:
          - portFree: true
            message: Port [SERVICE_PORT] is in use.
      - id: DB_SERVER
        label: SQL Server
        default: localhost
        required: true
      - id: DB_AUTH
        label: Authentication
        type: choice
        options: [Windows, SQL]
        default: Windows
      - id: DB_USER
        label: User
        when: DB_AUTH = "SQL"
      - id: DB_PASS
        label: Password
        type: password
        when: DB_AUTH = "SQL"
    actions:
      - label: Test connection
        run: test-sql
        arguments: "Server=[DB_SERVER];User=[DB_USER];Password=[DB_PASS];Auth=[DB_AUTH]"
```

Field types: `text`, `password`, `number` (`min`, `max`), `port`, `path`, `choice` (`options`), `checkbox` (`default: true|false`), `url`, `email`, `multiline` (`rows`). Also `pattern` (regular expression), `hint`, `when`. Built-in test buttons (`run`): `test-sql`, `test-port`, `test-http`, `test-path`.

Page options: `when` (show only when it holds, for example `&Server=3` when the feature Server is selected), `flow: install | upgrade | both` (an install-only page keeps its values for the upgrade), `card`, `buttons`.

## Free layout with blocks

A page or a standard screen can use `blocks` instead of `fields`. Exactly one kind per block: `text`, `field`, `image`, `link`, `action`, `group`, `columns`, `spacer`, `part`, `button`, `divider`, `callout`, `list`.

```yaml
pages:
  - id: Database
    title: Database connection
    blocks:
      - text: Enter the server that holds the [ProductName] data.
      - columns:
          - - field: { id: DB_HOST, label: Server, default: localhost, required: true }
          - - field: { id: DB_PORT, label: Port, type: port, default: 1433 }
      - group: Sign in
        blocks:
          - field: { id: DB_LOGIN, label: Authentication, type: choice, options: [Windows, SQL], default: Windows }
          - field: { id: DB_LOGIN_USER, label: User, when: DB_LOGIN = "SQL" }
      - action: { label: Test connection, run: test-sql, arguments: "Server=[DB_HOST],[DB_PORT]" }
      - callout: The account needs db_owner on the database.
        kind: info
      - link: Where do I find these values?
        url: https://example.com/help/db
```

## Changing the standard screens

```yaml
ui:
  screens:
    welcome:
      title: Welcome to Contoso Sync
      blocks:
        - image: assets/banner.png
          height: 120
          align: center
        - text: This wizard installs [ProductName] [ProductVersion].
        - part: upgradeNotice
    folder:
      flow: install              # ask for the folder only on a first install
    ready:
      hidden: true
    finish:
      blocks:
        - part: resultMessage
        - part: launchApp
        - field: { id: OPEN_NOTES, type: checkbox, label: Open the release notes }
      actions:
        - on: next
          when: OPEN_NOTES = "1"
          open: docs/ReleaseNotes.html     # an installed file, relative to the install folder
```

Required parts that a custom `blocks` list must keep (without `when`): license `licenseText` and `licenseAccept`, folder `folderPicker`, features `featureList`, progress `progressBar`, maint `maintenanceOptions`. Optional parts: welcome `logo`, `title`, `subtitle`, `hint`, `upgradeNotice`; folder and features `diskSpace`; ready `summary`; progress `progressStatus`; finish `resultMessage`, `launchApp`; fail `errorDetails`, `logLink`.

`hidden: true` works on `welcome`, `folder` and `ready` only. `flow` works on `welcome`, `license`, `folder`, `features` and `ready`.

## Buttons and screen actions

```yaml
ui:
  screens:
    ready:
      buttons:
        - { id: help, text: Help, action: { open: "https://example.com/help" }, side: start }
        - { button: back }
        - { button: next, text: Install now }
        - { button: cancel }
```

`actions` rules run `on: enter | next | change | click` (with `target` for change and click), optionally `when`, and do one thing: `open` (https address, installed file on finish, or `${asset:Name}`), `run` with `args` (as the user, modern UI only), `goto` (a page id or a standard screen), `copy` (to the clipboard), `set` with `value` (a public property), or `message` with `title` and `kind`. Not on the progress and features screens.

## Validation outside a field

Top-level `checks` test any value when the user presses Next on a screen or page (`on`, default `ready`), and again when the install starts. Exactly one kind each: `folderExists`, `fileExists`, `contains`, `notContains`, `empty`, `writable`, `freeSpaceMb`, `matches`, `equals`, `notEquals`, `portFree`, `reachable`, `script`.

```yaml
checks:
  - id: data-drive
    value: "[INSTALLDIR]"
    freeSpaceMb: 2048
    message: The drive of [INSTALLDIR] needs 2 GB free.
    on: folder
  - id: api-reachable
    value: "[API_URL]"
    reachable: true
    severity: warning
    message: "[API_URL] does not answer. You can continue and set it later."
    on: Server
```

## Languages and texts

```yaml
ui:
  languages: [en, he]
texts:
  serverTitle:
    en: Server settings
    he: הגדרות שרת
pages:
  - id: Server
    title: ${text:serverTitle}
```

Any UI text (titles, descriptions, labels, hints, block texts, messages) can be `${text:key}`. A missing translation is warning INS3128. Built-in texts are replaced with `ui.strings` (keys in `docs/languages.md`).
