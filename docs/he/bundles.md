<div dir="rtl">

# חבילות משולבות: ‏setup.exe אחד לכמה חבילות

`setup.exe` (ה-bootstrapper) מתקין את התוכנות הנדרשות (`prerequisites`) ואחר כך את ה-MSI שלכם. עם `bundle.chain` הוא מתקין גם חבילות נוספות: קובצי MSI אחרים, תיקונים (‎.msp) ותוכניות התקנה (‎.exe), לפי הסדר שכתבתם, וה-MSI שלכם נכנס במקום שבחרתם.

‏setup.exe עם שרשרת מתנהג כמו מוצר אחד:

- **רשומה אחת באפליקציות ותכונות.** החבילה נרשמת בעצמה, וקובצי ה-MSI שבשרשרת מוסתרים מאחוריה, אלא אם כתבתם `visible: true`.
- **הסרה** מאפליקציות ותכונות מסירה את השרשרת בסדר הפוך, רק את החבילות שה-bundle התקין בעצמו. חבילה שכבר הייתה במחשב לפניו נשארת, כי תוכנות אחרות עשויות להשתמש בה.
- **שדרוג.** ‏setup.exe חדש יותר מוצא את הגרסה הקודמת (לפי ה-UpgradeCode של החבילה), מתקין את השרשרת החדשה, ואז נותן לגרסה הישנה להסיר את מה שכבר לא נמצא בשרשרת.
- **אין שנמוך גרסה.** כשמותקנת גרסה חדשה יותר, ‏setup.exe עוצר עם קוד יציאה 1638 והודעה ברורה.
- **ביטול (rollback).** כשחבילה חיונית נכשלת, החבילות שהותקנו בהרצה הזו מוסרות שוב, מהאחרונה לראשונה.

## דוגמה

</div>

```yaml
bundle:
  chain:
    - name: Contoso Agent
      source: packages/ContosoAgent.msi
      properties: { AGENT_MODE: server }
      when: { arch: [x64, arm64] }
    - product                          # ה-MSI שלכם; בסוף אם לא כתבתם אותו
    - name: Contoso Viewer
      url: https://downloads.contoso.com/viewer/2.1/ViewerSetup.exe
      sha256: 9f2c...                  # 64 ספרות הקסדצימליות
      arguments: /S
      uninstallArguments: /S /uninstall
      detect:
        - registry: { key: "HKLM\\SOFTWARE\\Contoso\\Viewer", value: Version, minVersion: "2.1" }
      vital: false
```

<div dir="rtl">

דוגמה שאפשר לבנות נמצאת ב-[samples/bundle-chain](../../samples/bundle-chain/README.md). כל המפתחות מתוארים ב-[Bundles](../bundles.md) וב-[YAML reference](../yaml-reference.md#chainpackage).

## הפריטים בשרשרת

| מפתח | משמעות |
|---|---|
| `product` | ה-MSI שהפרויקט בונה. כותבים אותו כפריט פשוט ברשימה. |
| `name` | השם בחלון ההתקדמות. חובה. |
| `id` | מזהה קבוע, ברירת המחדל נגזרת מהשם. לא משנים אותו בין גרסאות: שדרוג משאיר כל חבילה שה-<span dir="ltr">id</span> שלה עדיין בשרשרת. |
| `source` או `url` עם `sha256` | הקובץ: מוטמע ב-setup.exe, או מורד ב-<span dir="ltr">https</span> ונבדק מול ה-<span dir="ltr">SHA-256</span>. |
| `arguments` | ל-exe: ארגומנטים להתקנה. ל-msi ול-msp: ארגומנטים נוספים ל-<span dir="ltr">msiexec</span>. |
| `uninstallArguments`, ‏`repairArguments` | רק ל-exe. בלי ארגומנטים להסרה, ה-exe לא יוסר אף פעם. |
| `properties` | רק ל-msi ול-msp: מאפיינים ציבוריים, למשל `{ AGENT_MODE: server }`. |
| `detect` | אותם כללים כמו ב-<span dir="ltr">prerequisites</span>. ברירת מחדל: msi לפי ה-<span dir="ltr">ProductCode</span>, ‏msp לפי קוד התיקון. |
| `when` | מתקינים רק כשהתנאי מתקיים: `arch`, ‏`minOsBuild`, ‏`property` (מאפיין משורת הפקודה של setup.exe). |
| `vital` | ברירת מחדל true: כישלון עוצר ומבטל. ‏false: הכישלון נרשם ביומן וההתקנה ממשיכה. |
| `visible` | רק ל-msi: להשאיר לו רשומה משלו באפליקציות ותכונות. |

## שורת הפקודה

| פקודה | מה היא עושה |
|---|---|
| <span dir="ltr">`setup.exe /repair`</span> | מתקן את כל קובצי ה-msi המותקנים ומתקין את מה שחסר. |
| <span dir="ltr">`setup.exe /uninstall`</span> | מסיר את השרשרת בסדר הפוך ואת הרשומה באפליקציות ותכונות. |
| <span dir="ltr">`setup.exe /quiet`</span> | התקנה או שדרוג בלי שאלות. |

קודי יציאה: 0 הצלחה, 3010 הצלחה שדורשת הפעלה מחדש, 1602 בוטל, 1638 מותקנת גרסה חדשה יותר, אחרת קוד היציאה של החבילה שנכשלה.

## שימו לב

- חבילה להתקנה למחשב כולו מבקשת הרשאת מנהל פעם אחת, לכל השרשרת. חבילה למשתמש בלבד רצה בלי הרשאת מנהל, ולכן כל החבילות בה צריכות להתקין למשתמש.
- התוכנות הנדרשות (`prerequisites`) לא מוסרות בהסרה או בביטול, כי תוכנות אחרות עשויות להשתמש בהן.
- ‏exe מוסר בביטול רק אם יש לו `uninstallArguments`.
- חבילה בלי `chain` מתנהגת בדיוק כמו קודם, בלי רשומה משלה באפליקציות ותכונות.

</div>
