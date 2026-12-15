// Hebrew strings: the "Translations" page. The same keys as en/texts.ts.
import type { StringKey } from "../en";

export const heTexts: Partial<Record<StringKey, string>> = {
  "nav.texts": "תרגומים",
  "page.texts.intro": "מפתח טקסט בכל שורה, ועמודה לכל שפה של ההתקנה. משתמשים במפתח כ-${text:key} בכל טקסט במסכי ההתקנה.",
  "texts.add": "הוספת מפתח טקסט",
  "texts.tools": "כלי תרגום",
  "texts.search": "חיפוש מפתחות וטקסטים",
  "texts.onlyMissing": "רק תרגומים חסרים ({count})",
  "texts.export": "ייצוא CSV",
  "texts.import": "ייבוא CSV",
  "texts.importFile": "קובץ CSV לייבוא",
  "texts.exported": "{count|יוצא מפתח אחד|יוצאו # מפתחות}.",
  "texts.imported": "{count|יובא מפתח אחד|יובאו # מפתחות}.",
  "texts.importIgnored": "עמודות שאינן שפה של הפרויקט דולגו: {columns}.",
  "texts.key": "מפתח הטקסט",
  "texts.default": "ברירת מחדל",
  "texts.actions": "פעולות",
  "texts.delete": "מחיקת המפתח {key}",
  "texts.empty": "עדיין אין מפתחות טקסט. מפתח מחזיק טקסט אחד לכל שפה, וכך ההתקנה מציגה לכל משתמש את השפה שלו. מוסיפים מפתח, או הופכים טקסט שהוקלד למפתח מרשימת ההוספה של כל שדה טקסט.",
  "texts.noMatch": "אין מפתח שמתאים. נקו את החיפוש או את סינון החסרים.",
  "texts.missingCell": "אין עדיין תרגום בשפה הזו. מוצג טקסט שפת ברירת המחדל.",
  "texts.sameEverywhere": "(זהה בכל השפות)",
  "texts.oneLanguage": "בפרויקט שפה אחת ולכן יש עמודה אחת. מוסיפים שפות כדי לתרגם.",
  "texts.openLook": "בחירת שפות",
  "texts.onlyMissingRule": "למפתח חסר תרגום כשלפחות לשפה אחת בפרויקט אין ערך והמפתח אינו ערך יחיד לכל השפות. מפתח חדש וריק נספר כחסר.",
};
