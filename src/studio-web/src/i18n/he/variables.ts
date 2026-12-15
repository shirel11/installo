// Hebrew strings: the "Variables and assets" page. The same keys as en/variables.ts.
import type { StringKey } from "../en";

export const heVariables: Partial<Record<StringKey, string>> = {
  "nav.values": "משתנים ונכסים",
  "page.values.intro": "נותנים שם לערך או לקובץ פעם אחת, ומשתמשים בו בכל מקום בפרויקט.",
  "vals.used.none": "עוד לא בשימוש",
  "vals.used.one": "בשימוש פעם אחת",
  "vals.used.many": "בשימוש {count} פעמים",
  "vals.copyRef": "העתקת {ref}",
  "vals.assets.title": "נכסים",
  "vals.assets.intro": "נכס הוא קובץ עם שם: סמל, לוגו, טקסט רישיון. משתמשים בו כ-${asset:name} בכל מקום שמקבל קובץ.",
  "vals.assets.empty": "עדיין אין נכסים. מוסיפים את הסמל או הלוגו פעם אחת ומפנים אליו בשם מהמוצר, מהקיצורים ומהמסכים.",
  "vals.assets.add": "הוספת נכס",
  "vals.asset.name": "שם הנכס",
  "vals.asset.file": "קובץ",
  "vals.asset.description": "למה הוא משמש (לא חובה)",
  "vals.asset.browse": "בחירת קובץ",
  "vals.asset.type.icon": "סמל",
  "vals.asset.type.image": "תמונה",
  "vals.asset.type.text": "טקסט",
  "vals.asset.type.other": "קובץ",
  "vals.asset.preview": "תצוגה מקדימה של {name}",
  "vals.asset.row": "נכס {name}",
  "vals.var.row": "משתנה {name}",
  "vals.col.name": "שם",
  "vals.col.value": "ערך",
  "vals.nameExample": "משתמשים בו כ-{ref}",
};
