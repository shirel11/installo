# Installer languages

Installo writes the installer UI in the language of your product. Eleven languages are built in. A language is one JSON file, so adding another one needs no code.

## Supported languages

| Culture | Language | LCID | ANSI codepage | Direction |
|---|---|---|---|---|
| `en` | English | 1033 | 1252 | left to right |
| `he` | Hebrew | 1037 | 1255 | right to left |
| `de` | German | 1031 | 1252 | left to right |
| `fr` | French | 1036 | 1252 | left to right |
| `es` | Spanish | 3082 | 1252 | left to right |
| `it` | Italian | 1040 | 1252 | left to right |
| `pt-BR` | Portuguese (Brazil) | 1046 | 1252 | left to right |
| `ru` | Russian | 1049 | 1251 | left to right |
| `ar` | Arabic | 1025 | 1256 | right to left |
| `ja` | Japanese | 1041 | 932 | left to right |
| `zh-CN` | Chinese (Simplified) | 2052 | 936 | left to right |

The LCID is written to `ProductLanguage` and to the Template of the summary information. The codepage is the codepage of the MSI database and of the summary information. Both come from the language file, so they are always correct for the language.

## Choosing the language

One language, the simple case. `product.language` takes an LCID number or a culture name:

```yaml
product:
  name: Acme Agent
  language: de        # same as 1031
```

A regional name finds its language (`de-AT` is `de`, `pt-PT` is `pt-BR`). A language Installo has no texts for is an error (INS1106) when written as a name. An LCID number without texts is accepted, the dialogs then use English (INS3105) and the codepage follows Windows.

Several languages. List them in `ui.languages`; the first one is the default:

```yaml
ui:
  languages: [en, de, fr, he]
```

Without `product.language`, the first listed language is the product language. If both are set and differ, `product.language` stays the default (INS1108).

## How the language is picked at run time

With the modern UI (`ui.style: modern`, the default) the MSI carries the texts of every listed language, one resource per language (`strings.<culture>.txt`) and a list (`languages.txt`). When setup starts, the UI chooses in this order:

1. The property `INSTALLO_LANG`, for example `msiexec /i app.msi INSTALLO_LANG=de`.
2. The Windows display languages of the user, in the order of their preference list. A language matches by exact name (`de-DE` to `de`) or by the language (`pt-PT` to `pt-BR`). Traditional Chinese (`zh-TW`, `zh-HK`) never matches Simplified.
3. The default language (the first entry of `ui.languages`).

Right to left layout and the base text table come from data in the chosen resource (`_Rtl`, `_Base`), not from the language name. Text the resource does not have falls back to English, key by key.

### Limits

- The classic dialogs (`ui.style: classic`, the fallback dialogs of the modern UI and `/qb` basic progress) use the default language only. They are written once, in one database codepage, and are not selected at run time (INS3104 warns when `ui.languages` has several languages and the style is `classic`). Language transforms inside the MSI are not used for this.
- The Windows Installer error table and the action texts (`ErrorMessages`, `ActionTexts`) are English in every language.
- `setup.exe` (the bundle bootstrapper) has its own English and Hebrew texts and is not part of this.

## Changing texts: `ui.strings`

Replace any text per language. Keys are the keys of the language files (see below). Unknown keys are a warning with a suggestion (INS1109), and a text with other placeholders than the original is a warning too (INS3103).

```yaml
ui:
  languages: [en, de]
  strings:
    en:
      Eui.WelcomeTitle: "Welcome to %PRODUCT%"
    de:
      Eui.WelcomeTitle: "Willkommen bei %PRODUCT%"
      WelcomeText: "Der Assistent installiert [ProductName]."   # classic dialog text, default language only
```

Key groups:

| Prefix | What | Where it shows |
|---|---|---|
| none (`Next`, `WelcomeTitle` ...) | Classic MSI dialogs | classic UI, default language |
| `UIText.` | Rows of the `UIText` table (feature status lines, units) | classic UI |
| `Eui.` | Modern UI texts | modern UI |
| `EuiPage.` | Field validation and check messages of custom pages | modern UI |

In the Studio, the Translations page lists every built-in text in the group "Built-in screen texts", by screen, with the shipped text of each language of the project. Editing a cell writes exactly the `ui.strings.<culture>.<Key>` entry shown above (for example `ui.strings.he.Eui.WelcomeTitle`); a changed cell is marked "Modified" and its undo button removes the entry again. The CSV export of that page includes the built-in texts with the key `builtin:<Key>` and the text in use; the import turns a value that differs from the shipped text into an override. A language of the project that is not the product language or in `ui.languages` is ignored by the build (the Studio only shows the project's languages).

Placeholders stay as they are: `[ProductName]`, `[ProductVersion]`, `[INSTALLDIR]`, `[1]` in classic text, and `%PRODUCT%`, `%VERSION%`, `%OLD%`, `%DIR%`, `%CODE%`, `%1`, `%2` in modern text. A `&` marks the keyboard accelerator.

## Your own texts: `texts`

`ui.strings` replaces the built-in texts. For the texts you write yourself (a custom page title, a field label, a block text, a feature title) define a key under `texts` with a translation per language and refer to it as `${text:key}`:

```yaml
ui:
  languages: [en, de]
texts:
  server: { en: Server, de: Server }
  intro: { en: Enter the database server., de: Geben Sie den Datenbankserver ein. }
pages:
  - id: database
    title: ${text:server}
    blocks:
      - text: ${text:intro}
```

The strings resource of each language carries the lines `Text.<key>=...` (the reserved prefix `Text.`). The modern UI resolves a reference when it loads the pages, in the language it chose: the text of that language, else the default language, else the key name. The classic dialogs and the MSI tables use the default language. A key without a translation for a listed language is the warning INS3128, an unknown key the error INS1138. Details and the full list of places: [variables-and-texts.md](variables-and-texts.md).

## Adding a language

1. Copy `src/Installo.Core/Build/Ui/Languages/en.json` to `<culture>.json` (for example `nl.json`).
2. Translate the values. Keep every key, placeholder and the number of `&` accelerators. Edit `_meta`: `culture`, `name`, `nativeName`, `lcid`, `codepage` (the ANSI codepage of the language), `rtl`, and `native` set to `false`.
3. Build. The file is embedded automatically. The unit test `UiLanguageTests` checks that the key set equals English, that placeholders match, and that every text fits the codepage.

No native code changes are needed: for a language the native handler does not know, the build writes all texts into the strings resource, and the handler falls back to English per missing key.

## Preview

The Studio preview and the `preview` operation take `lang=<culture>` for every language above (`lang=ar` draws right to left). Without `lang` the preview uses the product language.
