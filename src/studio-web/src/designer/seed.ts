// The texts of new content (a page, a block, a footer button). They are written into the project, so they are in the language
// of the PROJECT (the first of `ui.languages`, else `product.language`), never in the language the Studio is shown in.
import { languageOf } from "../screens/look/languages";
import type { Path } from "../screens/experience/blocks";

export interface SeedTexts {
  page: string;
  text: string;
  field: string;
  heading: string;
  group: string;
  link: string;
  action: string;
  button: string;
}

const SEEDS: Record<"en" | "he", SeedTexts> = {
  en: { page: "New page", text: "New text", field: "New field", heading: "New heading", group: "New group", link: "More information", action: "Run", button: "Help" },
  he: { page: "מסך חדש", text: "טקסט חדש", field: "שדה חדש", heading: "כותרת חדשה", group: "קבוצה חדשה", link: "מידע נוסף", action: "הפעלה", button: "עזרה" },
};

/** Languages of the project, the default first: `ui.languages`, else the language of `product.language`, else English. */
export function projectLanguages(get: (p: Path) => unknown): string[] {
  const listed = get(["ui", "languages"]);
  const list = Array.isArray(listed) ? listed.filter((x): x is string => typeof x === "string" && x !== "") : [];
  if (list.length > 0) return list;
  return [languageOf(get(["product", "language"]))?.culture ?? "en"];
}

/** The default language of the project (a culture name such as `en` or `he`). */
export const defaultLanguage = (get: (p: Path) => unknown): string => projectLanguages(get)[0]!;

/** The seed texts for a language; a language without its own set gets English. */
export function seedTexts(culture: string): SeedTexts {
  return culture.toLowerCase().split("-")[0] === "he" ? SEEDS.he : SEEDS.en;
}
