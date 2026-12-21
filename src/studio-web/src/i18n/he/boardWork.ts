// Hebrew strings: the install-time lane of the flow board: steps and scripts by stage. The same keys as en/boardWork.ts. Instructions are written as verbal nouns or plurals, never the masculine singular imperative.
import type { StringKey } from "../en";

export const heBoardWork: Partial<Record<StringKey, string>> = {
  "board.work.title": "בזמן ההתקנה",
  "board.work.sub": "מה ההתקנה עושה אחרי הלחיצה על התקנה, לפי הסדר שבו זה קורה. גרירת שלב לעמודה אחרת משנה את מועד הריצה שלו.",
  "board.work.removed": "כשהמוצר מוסר",
  "board.work.filesAuto": "ההתקנה מעתיקה את קבצי המוצר בעצמה. אין מה להגדיר כאן.",
  "board.work.empty": "עדיין אין כאן כלום.",
  "board.work.add": "הוספה",
  "board.work.addTo": "הוספת שלב אל: {lane}",
  "board.work.moveTo": "העברה אל",
  "board.work.moveFor": "העברה אל: {name}",
  "board.work.open": "פתיחה: {name}",
  "board.work.script": "סקריפט",
  "board.work.runs": "מריץ את {file}",
  "board.work.runsScript": "מריץ סקריפט",
  "board.work.scriptFixed": "מועד הריצה של סקריפט קבוע. אפשר לשנות אותו בדף הסקריפטים.",
};
