# Variables, assets and texts

Name a value once, use it everywhere. Three kinds of named values share one syntax, `${...}`:

| You write | What it is | Defined under | Replaced |
|---|---|---|---|
| `${name}` | A build variable (a version, a server name) | `variables`, `profiles`, `--var` | at parse time |
| `${asset:name}` | A file (icon, image, license) | `assets` | at parse time, by the file path |
| `${text:key}` | A text with a translation per language | `texts` | modern UI: at run time, for the language the end user has. Everything else: at build time, in the default language |

Write `$${` for a literal `${`. MSI properties such as `[ProductName]` and `[INSTALLDIR]` are not touched by any of this.

In a YAML flow mapping (`{ ... }`) quote a value that starts with `${`: `{ id: DB_USER, label: "${text:user}" }`.

## Variables

```yaml
variables:
  company: Acme
profiles:
  prod:
    server: example.com
product:
  name: ${company} Agent
```

See [profiles](profiles.md). The built-in variables are `${git.tag}`, `${git.version}`, `${git.commit}`, `${git.shortCommit}`, `${git.branch}` and `${env:NAME}`.

## Assets: named files

```yaml
assets:
  logo: assets/logo.png
  appicon: assets/app.ico
  terms:
    path: assets/license.md
    description: The license agreement
product:
  icon: ${asset:appicon}
  license: ${asset:terms}
ui:
  logo: ${asset:logo}
pages:
  - id: welcome2
    title: Hello
    blocks:
      - image: ${asset:logo}
        height: 80
```

- The value is a path relative to the YAML file, or a mapping with `path` and an optional `description`. The path may use `${variables}`.
- `${asset:name}` is replaced by the path, so it works wherever a file path is accepted: `product.icon`, `product.license`, `ui.logo`, image blocks, shortcut icons, file sources and so on.
- An unknown name is an error with a suggestion (INS1137). A file that does not exist is an error at the asset definition (INS1149). An asset path cannot refer to another asset (INS1139).
- The Studio lists the assets with their type (icon, image, text, other) by file extension.

## Texts: translatable by key

```yaml
ui:
  languages: [en, he, de]
texts:
  greeting:
    en: Welcome
    he: ברוכים הבאים
    de: Willkommen
  brand: Acme                  # a plain string is the same in every language
pages:
  - id: database
    title: ${text:greeting}
    blocks:
      - text: ${text:greeting}, ${text:brand}!
      - field: { id: DB_SERVER, label: "${text:server}", hint: "${text:serverHint}" }
```

Where a key can be used: the `title` and `description` of a custom page and of a standard screen (`ui.screens`), every block text (`text`, a group heading, a link label), field `label` and `hint`, action `label`, and the `title` and `description` of a feature. Anywhere else a reference is replaced at build time by the default language text (the product description, shortcut names, requirement messages and so on).

How it is resolved:

1. The language is the first of: the language the end user chooses or has (see [languages](languages.md)), then the default language (the first entry of `ui.languages`, or `product.language`).
2. A language without its own text shows the default language text; when that is missing too, the key name is shown.
3. `[ProductName]`, `[PROPERTY]` and the other placeholders inside a text are expanded after the key is resolved.
4. The modern UI gets the texts in its strings resources, `strings.<culture>.txt`, as lines `Text.<key>=...`. The classic dialogs and the MSI tables are written once, in the default language.

Checks:

| Code | Severity | When |
|---|---|---|
| INS1138 | Error | `${text:key}` names a key that is not under `texts` (the message suggests the closest key) |
| INS1139 | Error | A `texts` or `assets` entry is malformed |
| INS3128 | Warning | A key has no translation for a language of `ui.languages` |
| INS3129 | Info | A key is never used |

Limits: the values of `default`, `options`, `when`, `url` and ids are not texts and are always resolved in the default language. A text cannot refer to another text.

## In the Studio

`installo/references` (see the [server protocol](../src/Installo.Server/PROTOCOL.md)) lists everything a field can refer to, with the exact text to insert: variables, assets, texts, built-in values such as `[INSTALLDIR]`, the answers of custom pages, found software, features, services and accounts for permissions.
