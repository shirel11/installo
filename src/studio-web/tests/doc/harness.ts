import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { YamlDoc, applyEdits, type TextEdit } from "../../src/doc/yamlDoc";

const here = dirname(fileURLToPath(import.meta.url));

export type Eol = "lf" | "crlf";

/** Loads a fixture normalized to LF (git may check files out with CRLF), then converts it to the requested line ending. */
export function loadFixture(name: string, eol: Eol): string {
  const raw = readFileSync(join(here, "..", "fixtures", name), "utf8").replace(/\r\n/g, "\n");
  return eol === "crlf" ? raw.replace(/\n/g, "\r\n") : raw;
}

export const toEol = (s: string, eol: Eol): string => (eol === "crlf" ? s.replace(/\n/g, "\r\n") : s);

export interface Scenario {
  name: string;
  fixture: string;
  run: (doc: YamlDoc) => TextEdit[];
  /** The whole result must equal the original text with this one literal replacement (LF form; CRLF is derived). */
  expected: [from: string, to: string];
  /** Checks on the re-parsed value. */
  check?: (js: any) => void;
  /** Comments that are removed on purpose. */
  removesComments?: number;
}

export const commentsOf = (text: string): string[] => [...text.matchAll(/(?:^|\s)(#[^\r\n]*)/g)].map((m) => m[1]!);

export function occurrences(text: string, needle: string): number {
  let n = 0;
  for (let i = text.indexOf(needle); i >= 0; i = text.indexOf(needle, i + 1)) n++;
  return n;
}

export { YamlDoc, applyEdits };
