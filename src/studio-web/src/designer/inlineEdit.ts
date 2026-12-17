// Which document value an in-place text edit writes. The replica marks editable texts with data-edit (see replica/index.ts).
import { str } from "../doc/model";
import type { ButtonItem } from "../screens/experience/buttons";
import { findNode, type Path, type ScreenModel } from "../screens/experience/blocks";

export interface EditSpec {
  path: Path;
  /** The text the editor starts with: the value in the document, or the text the screen shows when the document has none. */
  value: string;
  multiline: boolean;
  /** Empty text removes the key (true) or cancels the edit (false). */
  optional: boolean;
  /** Set for a footer button: the text goes through the button edits (they write the default list first). */
  button?: ButtonItem;
  /** Set when the text is a text key reference: `path` is then the translation of the canvas language. */
  keyed?: string;
  /** The text before the edit: the project text, or the built-in text of the default language. */
  previous?: string;
  /** Set for a built-in text of the window (`ui.strings.<culture>.<key>`): written as an override, an empty text takes it away. */
  override?: { culture: string; key: string };
  /** What an emptied text is written as, instead of removing the key (the subtitle of a built-in screen: empty means no subtitle). */
  emptyValue?: string;
}

/**
 * `kind` is the value of data-edit, `blockKey` the data-block-path of the block the element sits in (undefined for the header),
 * `shown` the text on the replica. `null` when this element has nothing to write to (a part of the built-in layout).
 */
export function resolveEdit(model: ScreenModel, kind: string, blockKey: string | undefined, shown: string, get: (p: Path) => unknown, strings?: { culture: string; builtIn: (key: string) => string }): EditSpec | null {
  if (kind.startsWith("str:")) {
    if (!strings) return null;
    const key = kind.slice(4);
    const path: Path = ["ui", "strings", strings.culture, key];
    const previous = strings.builtIn(key);
    return { path, value: str(get(path)) || previous, multiline: false, optional: true, previous, override: { culture: strings.culture, key } };
  }
  // The own caption of the launch check box: the object form of ui.launchAfterInstall (the replica only marks it editable when the text is written).
  if (kind === "launchText") {
    const path: Path = ["ui", "launchAfterInstall", "text"];
    return { path, value: str(get(path)) || shown, multiline: false, optional: true, previous: str(get(path)) };
  }
  if (kind === "title" || kind === "description") {
    const path = [...model.base, kind];
    const standardDescription = kind === "description" && model.screen !== "custom";
    return { path, value: str(get(path)) || shown, multiline: false, optional: kind === "description" || model.screen !== "custom", emptyValue: standardDescription ? "" : undefined };
  }
  const node = blockKey ? findNode(model, blockKey) : undefined;
  const dp = node?.dataPath;
  if (!node || !dp) return null;
  let key: string | undefined;
  let optional = false;
  if (kind === "text") key = node.kind === "text" ? "text" : node.kind === "link" ? "link" : node.kind === "action" ? "label" : node.kind === "group" ? "group" : node.kind === "button" ? "button" : node.kind === "callout" ? "callout" : undefined;
  else if (kind === "label" && node.kind === "field") key = "label";
  else if (kind === "calloutTitle" && node.kind === "callout") {
    key = "title";
    optional = true;
  }
  else if (kind === "hint" && node.kind === "field") {
    key = "hint";
    optional = true;
  }
  if (!key) return null;
  const path = [...dp, key];
  return { path, value: str(get(path)), multiline: kind === "text" && node.kind === "text", optional };
}
