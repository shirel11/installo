// The plain language sentence of a step or a check ("Copies everything from the folder the user chose (TOOLKIT_PATH) into the install folder.").
// It reads the model only, so it is the same on the page, in the designer and in the tests.
import type { StringKey, TFunction } from "../../i18n";
import { formatMb, propertyOf, type CheckItem, type PathField, type StepItem } from "./model";

const k = (key: string): StringKey => key as StringKey;

/** The first letter of an English sentence in capitals (Hebrew has none). */
export const sentence = (text: string): string => (text === "" ? text : text[0]!.toUpperCase() + text.slice(1));

/**
 * A place or a value as a person says it: `[INSTALLDIR]` is "the install folder", `[TOOLKIT_PATH]` of a folder question is "the folder the user chose (TOOLKIT_PATH)",
 * `${asset:Name}` is "the file Name"; anything else stays as written.
 */
export function placeLabel(value: string, fields: readonly PathField[], t: TFunction): string {
  const v = value.trim();
  if (v === "") return t("steps.place.empty");
  const prop = propertyOf(v);
  if (prop === "INSTALLDIR") return t("steps.place.installDir");
  if (prop !== undefined) {
    const f = fields.find((x) => x.id === prop);
    if (f?.type === "path") return t("steps.place.chosenFolder", { name: prop });
    return t("steps.place.answer", { name: prop });
  }
  const inside = /^\[INSTALLDIR\][\\/]+(.+)$/.exec(v);
  if (inside) return t("steps.place.insideInstallDir", { sub: inside[1]!.replace(/[\\/]+$/, "") });
  const asset = /^\$\{asset:([^}]+)\}$/.exec(v);
  if (asset) return t("steps.place.asset", { name: asset[1]! });
  return v;
}

/** A list of patterns as one phrase: `a, b and c`. */
function listPhrase(items: readonly string[], t: TFunction): string {
  if (items.length <= 1) return items[0] ?? "";
  const head = items.slice(0, -1).join(", ");
  return t("steps.sum.and", { head, last: items[items.length - 1]! });
}

/** True when the source looks like a folder (a folder the user chose, or a path with no file name), so the sentence says "everything from". */
function looksLikeFolder(source: string, fields: readonly PathField[]): boolean {
  const prop = propertyOf(source);
  if (prop !== undefined) {
    const f = fields.find((x) => x.id === prop);
    return f ? f.type === "path" : prop === "INSTALLDIR";
  }
  const last = source.trim().replace(/[\\/]+$/, "").split(/[\\/]/).pop() ?? "";
  return !/\.[A-Za-z0-9]{1,6}$/.test(last) && !/[*?]/.test(last);
}

/** The sentence of a step. */
export function stepSummary(s: StepItem, fields: readonly PathField[], t: TFunction): string {
  const parts: string[] = [];
  const place = (v: string) => placeLabel(v, fields, t);
  const removedAfter = (folderOnly: boolean) => (s.onUninstall === "keep" ? t("steps.sum.kept") : t(folderOnly ? "steps.sum.removedFolder" : "steps.sum.removed"));
  switch (s.kind) {
    case "copy": {
      if (s.value.trim() === "") {
        parts.push(t("steps.sum.copy.empty"));
        break;
      }
      const to = s.to.trim() === "" ? t("steps.place.empty") : place(s.to);
      parts.push(t(looksLikeFolder(s.value, fields) ? "steps.sum.copy.folder" : "steps.sum.copy.file", { from: place(s.value), to }));
      if (s.include.length > 0) parts.push(t("steps.sum.only", { list: listPhrase(s.include, t) }));
      if (s.exclude.length > 0) parts.push(t("steps.sum.skips", { list: listPhrase(s.exclude, t) }));
      if (s.overwrite === "never") parts.push(t("steps.sum.overwrite.never"));
      else if (s.overwrite === "newer") parts.push(t("steps.sum.overwrite.newer"));
      parts.push(removedAfter(false));
      break;
    }
    case "createFolder":
      parts.push(s.value.trim() === "" ? t("steps.sum.createFolder.empty") : t("steps.sum.createFolder", { path: place(s.value) }), removedAfter(true));
      break;
    case "delete":
      parts.push(
        s.value.trim() === ""
          ? t("steps.sum.delete.empty")
          : s.include.length > 0
            ? t("steps.sum.delete.matching", { list: listPhrase(s.include, t), path: place(s.value) })
            : t("steps.sum.delete", { path: place(s.value) }),
        t("steps.sum.noUndo"),
      );
      break;
    case "writeFile":
      parts.push(s.value.trim() === "" ? t("steps.sum.writeFile.empty") : t("steps.sum.writeFile", { path: place(s.value) }), removedAfter(false));
      break;
    case "run": {
      if (s.value.trim() === "") {
        parts.push(t("steps.sum.run.empty"));
        break;
      }
      parts.push(s.args !== "" ? t("steps.sum.run.args", { file: place(s.value), args: s.args }) : t("steps.sum.run", { file: place(s.value) }));
      if (s.rollback !== "") parts.push(t("steps.sum.run.rollback", { file: place(s.rollback) }));
      break;
    }
    case "closeApp":
      parts.push(s.value.trim() === "" ? t("steps.sum.closeApp.empty") : t("steps.sum.closeApp", { name: s.value }));
      break;
    default:
      parts.push(t("steps.sum.noKind"));
  }
  if (s.when !== "") parts.push(t("steps.sum.when", { condition: s.when }));
  return parts.join(" ");
}

/** The sentence of a check. `subject` is what is checked: the named field (`fieldSubject`, else "this field") for a field level check, else the value. */
export function checkSummary(c: CheckItem, scope: "top" | "field", fields: readonly PathField[], t: TFunction, fieldSubject?: string): string {
  const subject = scope === "field" ? (fieldSubject ?? t("steps.subject.field")) : c.value.trim() === "" ? t("steps.subject.empty") : placeLabel(c.value, fields, t);
  const v = c.kindValue;
  const yes = v !== false;
  const parts: string[] = [];
  switch (c.kind) {
    case "folderExists":
      parts.push(t(yes ? "steps.sum.check.folderExists" : "steps.sum.check.folderMissing", { subject }));
      break;
    case "fileExists":
      parts.push(t(yes ? "steps.sum.check.fileExists" : "steps.sum.check.fileMissing", { subject }));
      break;
    case "contains":
      parts.push(c.list.length === 0 ? t("steps.sum.check.contains.empty", { subject }) : t("steps.sum.check.contains", { subject, list: listPhrase(c.list, t) }));
      break;
    case "notContains":
      parts.push(c.list.length === 0 ? t("steps.sum.check.notContains.empty", { subject }) : t("steps.sum.check.notContains", { subject, list: listPhrase(c.list, t) }));
      break;
    case "empty":
      parts.push(t(yes ? "steps.sum.check.empty" : "steps.sum.check.notEmpty", { subject }));
      break;
    case "writable":
      parts.push(t("steps.sum.check.writable", { subject }));
      break;
    case "freeSpaceMb": {
      const mb = typeof v === "number" ? v : Number(v);
      const size = Number.isFinite(mb) && mb > 0 ? formatMb(mb) : undefined;
      parts.push(size ? t("steps.sum.check.freeSpace", { subject, size: `${size.value} ${size.unit}` }) : t("steps.sum.check.freeSpace.empty", { subject }));
      break;
    }
    case "matches":
      parts.push(typeof v === "string" && v !== "" ? t("steps.sum.check.matches", { subject, pattern: v }) : t("steps.sum.check.matches.empty", { subject }));
      break;
    case "equals":
      parts.push(t("steps.sum.check.equals", { subject, text: String(v ?? "") }));
      break;
    case "notEquals":
      parts.push(t("steps.sum.check.notEquals", { subject, text: String(v ?? "") }));
      break;
    case "portFree":
      parts.push(t("steps.sum.check.portFree", { subject }));
      break;
    case "reachable":
      parts.push(t("steps.sum.check.reachable", { subject }));
      break;
    case "script":
      parts.push(typeof v === "string" && v !== "" ? t("steps.sum.check.script", { script: placeLabel(v, fields, t) }) : t("steps.sum.check.script.empty"));
      break;
    default:
      parts.push(t("steps.sum.noKind"));
  }
  parts.push(c.severity === "warning" ? t("steps.sum.warns") : t("steps.sum.blocks"));
  if (c.when !== "") parts.push(t("steps.sum.when", { condition: c.when }));
  return parts.join(" ");
}

/** The card title of a kind, for a step or a check. */
export const kindTitle = (family: "step" | "check", kind: string | undefined, t: TFunction): string => (kind ? t(k(`steps.${family}.${kind}`)) : t("steps.kind.none"));
