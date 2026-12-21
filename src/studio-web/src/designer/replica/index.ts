/**
 * Installer window replica: a pure HTML/CSS picture of the native installer window of src/Native/EmbeddedUi (Ui.cpp).
 * No store, no RPC, no Fluent components. The designer layers selection, drag and drop and inline editing on top of it.
 *
 * <InstallerReplica screen={ScreenModel} product={{ name, version, manufacturer?, logoUrl?, license? }} lang="en" | "he" dark accent zoom
 *                   renderBlock={(info) => ReactNode} resolveImage={(path) => url} />
 *
 * Geometry: 1 DIP = 1 CSS px. The client area is 640x480 under a 32px title bar; the whole window is scaled with a CSS transform by `zoom`
 * (the outer element has the scaled size, so it takes the right room in a layout). `lang="he"` sets dir="rtl" and every position is logical.
 * Colors are the CSS custom properties --ir-bg, --ir-card, --ir-card-border, --ir-text, --ir-text-dim, --ir-ctrl, --ir-ctrl-border,
 * --ir-footer, --ir-footer-line, --ir-disabled, --ir-error, --ir-success, --ir-field, --ir-accent, --ir-accent-text on the root (data-replica-root).
 *
 * Every standard screen is drawn the same way: header (title and subtitle; the built-in subtitle stays until `description` is written), the bordered card when
 * `screen.card` says so, and a page host that flows the screen's blocks (for a screen without blocks: its built-in parts). So the built-in look and an edited
 * layout are identical. The footer follows `screen.buttons` (the written list, else the default set); `renderButton` wraps each button and
 * `showHiddenButtons` draws hidden ones faintly in their place. `resolveText` maps `${text:key}` references to the text of a language before the
 * placeholders are expanded. Pieces of the window that are not elements carry `data-fixed="logo|hint|manufacturer|status|card"`.
 *
 * Optional flow context: action (install | repair | remove), first, finalPage, cancelVisible, oldVersion (an upgrade), installDir, errorCode, errorText, progress, needsElevation, restartNote (resultMessage is 0 high without it), pathError (folderPicker is 22 taller).
 *
 * Data attributes (all on real elements, for hit testing):
 * - data-block-path: BlockNode.key of every block and part (the key findNode() and locate() take, for example "pages.0.blocks.2" or
 *   "ui.screens.license.blocks.0"). data-block-rel is the same path relative to the screen's blocks list ("2", "1.columns.0.3").
 * - data-block-kind: text | field | image | link | action | group | columns | spacer | part. data-block-part: the part name.
 * - data-locked="true": a required part of its screen.
 * - data-drop-container: Container.key of every list (page host, group body, each column); equals the blocks path of the list.
 * - data-edit="title" | "description": header title and subtitle (on the welcome screen the title and the body text).
 *   data-edit="text": text, link, action label and group heading. data-edit="label" | "hint": field label and hint.
 * - data-button-path (footer buttons): `<screen base>.buttons.<n>`; data-button-id, data-hidden, data-virtual (default list, not written yet); data-edit="button".
 * - data-replica-root, data-replica-titlebar, data-replica-client, data-replica-footer, data-replica-host, data-replica-button="back|next|cancel|copy|browse|show|action".
 *
 * `renderBlock` receives { node, element, locked, containerKey, depth } and returns what to put in the tree; return `element` itself
 * or a wrapper around it. It is called for the blocks of a block layout and for the parts of the classic layout of a standard screen.
 */
import { makeEnv } from "./env";
import { screenTexts, standardLabels } from "./screens";
import { euiKey, stripMnemonic } from "./strings";
import type { InstallerReplicaProps, ReplicaProduct, ReplicaScreen } from "./types";
import type { ReplicaLang } from "./strings";
export { InstallerReplica } from "./InstallerReplica";
export { replicaStrings, expandText, windowTitle, stripMnemonic, stripIsolates, isolateRuns, isolateLtr, bidiText, hasRtl, euiKey, builtInByKey } from "./strings";
export type { ReplicaLang, ReplicaStrings, ReplicaStringKey, ReplicaVars } from "./strings";
export { paletteVars, resolveAccent, LIGHT, DARK, DEFAULT_ACCENT, DEFAULT_ACCENT_DARK } from "./palette";
export type { BlockRenderInfo, ButtonRenderInfo, InstallerReplicaProps, ReplicaAction, ReplicaProduct, ReplicaScreen } from "./types";

/** The `ui.strings` keys of the built-in title and subtitle of a screen (`Eui.WelcomeTitle`, `Eui.WelcomeText`...), for the action and the upgrade state given in `extra`. */
export function builtInKeys(screen: ReplicaScreen, extra: Partial<InstallerReplicaProps> = {}): { title: string | undefined; subtitle: string | undefined } {
  const env = makeEnv({ ...extra, screen: { ...screen, title: "", description: "", descriptionSet: false }, product: { name: "%PRODUCT%", version: "%VERSION%" }, lang: "en", plain: true });
  const { titleKey, subKey } = screenTexts(env);
  return { title: titleKey ? euiKey(titleKey) : undefined, subtitle: subKey ? euiKey(subKey) : undefined };
}

/** A text as the canvas shows it on `screen`: `${text:key}`, %PRODUCT%, %VERSION%, %NEXT% and the other placeholders replaced, and the bidi rule of the native UI applied in Hebrew. */
export function previewText(text: string, screen: ReplicaScreen, lang: ReplicaLang, product: ReplicaProduct, extra: Partial<InstallerReplicaProps> = {}): string {
  return makeEnv({ ...extra, screen, product, lang }).ex(text);
}

/**
 * The built-in texts of a screen in `lang`, with the placeholders left as the native table has them (`%PRODUCT%`), the `&` marker
 * taken out of the button texts. For writing the default-language value of a text key when the project had no text of its own.
 */
export function builtInTexts(screen: ReplicaScreen, lang: ReplicaLang, extra: Partial<InstallerReplicaProps> = {}): { title: string; description: string; buttons: { back: string; next: string; cancel: string } } {
  const props: InstallerReplicaProps = { ...extra, screen: { ...screen, title: "", description: "", descriptionSet: false }, product: { name: "%PRODUCT%", version: "%VERSION%" }, lang, plain: true };
  const env = makeEnv(props);
  const { title, sub } = screenTexts(env);
  const labels = standardLabels(env);
  return { title, description: sub, buttons: { back: stripMnemonic(labels.back), next: stripMnemonic(labels.next), cancel: stripMnemonic(labels.cancel) } };
}
