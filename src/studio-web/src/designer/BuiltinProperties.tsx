// The properties of a built-in part of the window (logo, title, subtitle, hint, manufacturer, status icon): what it is, where its text lives, and
// for a text the key it is bound to (see BoundText).
import { Button, makeStyles, tokens } from "@fluentui/react-components";
import { Image24Regular, LockClosed16Regular } from "@fluentui/react-icons";
import { TextField } from "../components/fields";
import { str } from "../doc/model";
import { useStore, useStudio, useT } from "../state/context";
import { BoundText } from "./BoundText";
import { MakeOwnScreenText } from "./MakeOwn";
import { isTextPart, type BuiltinId } from "./builtinParts";
import { BuiltinIcon } from "./Outline";
import { isolateRuns } from "./replica";
import { useController } from "./useController";
import { imagePath, useImageState } from "./useImages";

const useStyles = makeStyles({
  head: { display: "flex", flexDirection: "column", gap: "2px" },
  title: { margin: 0, display: "flex", alignItems: "center", gap: "6px", fontSize: "16px", lineHeight: "24px", fontWeight: 600 },
  sub: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground3 },
  lock: { display: "flex", gap: "6px", alignItems: "flex-start", margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
  note: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
  group: { display: "flex", flexDirection: "column", gap: "12px", minWidth: 0 },
  logoRow: { display: "flex", gap: "12px", alignItems: "flex-start" },
  logoField: { flexGrow: 1, minWidth: 0 },
  thumb: { width: "56px", height: "56px", flexShrink: 0, display: "grid", placeItems: "center", border: `1px solid ${tokens.colorNeutralStroke2}`, borderRadius: tokens.borderRadiusMedium, color: tokens.colorNeutralForeground3, overflow: "hidden" },
  thumbImg: { maxWidth: "100%", maxHeight: "100%", objectFit: "contain" },
});

const LABEL = { title: "blocks.screen.title", subtitle: "blocks.screen.description", hint: "designer.builtin.hint" } as const;

/** The logo file with a small thumbnail of it; a quiet note when the file cannot be read. */
function LogoField() {
  const t = useT();
  const styles = useStyles();
  const { doc } = useStudio();
  const file = imagePath(str(doc.get(["ui", "logo"])) ?? "", doc.get(["assets"]));
  const image = useImageState(file);
  return (
    <div className={styles.logoRow}>
      <div className={styles.logoField}>
        <TextField path={["ui", "logo"]} label={t("designer.fixed.logo")} helpKey="help.ui.logo" ltr refType="file" placeholder="assets/logo.png" />
        {image.failed && <p className={styles.note} role="status" data-logo-missing="">{t("designer.builtin.logoMissing")}</p>}
      </div>
      <div className={styles.thumb} role="img" aria-label={image.url ? t("look.logoPreview") : t("look.logoNone")} data-logo-thumb={image.url ? "ok" : "none"}>
        {image.url ? <img className={styles.thumbImg} src={image.url} alt="" /> : <Image24Regular />}
      </div>
    </div>
  );
}

/** The settings of a built-in part: where its text lives (bound to a translation key), the logo file, the manufacturer. Also what a welcome hero part shows. */
export function BuiltinBody({ id }: { id: BuiltinId }) {
  const t = useT();
  const store = useStore();
  const styles = useStyles();
  const ctl = useController();
  const { model } = ctl;
  const key = ctl.textKeyOf(id);
  // A standard screen with a text of its own shows that text, not the built-in one.
  const own = model.screen !== "custom" && ((id === "title" && model.title !== "") || (id === "subtitle" && model.descriptionSet));
  const ownText = id === "title" ? model.title : model.description;
  const field = id === "title" ? "title" : "description";
  return (
    <>
      {isTextPart(id) && key && (
        <div className={styles.group} role="group" aria-label={t("designer.builtin.screenText")}>
          <BoundText keyName={key} label={t(LABEL[id as keyof typeof LABEL] as never)}>
            {own && (
              <>
                <p className={styles.note} data-bound-replaced="">
                  {t("designer.bound.replaced")} {ownText !== "" && t("designer.bound.screenOwn", { text: isolateRuns(ownText) })}
                </p>
                <div>
                  <Button size="small" appearance="outline" onClick={() => store.setField([...model.base, field], "", { removeWhenEmpty: true })}>
                    {t("designer.bound.useBuiltin")}
                  </Button>
                </div>
              </>
            )}
          </BoundText>
        </div>
      )}
      {id === "logo" && (
        <div className={styles.group}>
          <p className={styles.note}>{t("designer.builtin.logoNote")}</p>
          <LogoField />
        </div>
      )}
      {id === "manufacturer" && (
        <div className={styles.group}>
          <p className={styles.note}>{t("designer.builtin.manufacturerNote")}</p>
          <TextField path={["product", "manufacturer"]} label={t("designer.builtin.manufacturer")} helpKey="help.product.manufacturer" refType="text" />
        </div>
      )}
      {id === "status" && <p className={styles.note}>{t("designer.builtin.statusNote")}</p>}
    </>
  );
}

/** Properties pane of a built-in part. */
export function BuiltinProperties({ id }: { id: BuiltinId }) {
  const t = useT();
  const styles = useStyles();
  const ctl = useController();
  return (
    <>
      <div className={styles.head}>
        <h3 className={styles.title}>
          <BuiltinIcon id={id} />
          {t(`designer.builtin.${id}` as never)}
        </h3>
        <p className={styles.sub}>{t("designer.props.element")}</p>
      </div>
      <p className={styles.lock} role="note">
        <LockClosed16Regular />
        {t("designer.builtin.fixedNote")}
      </p>
      <BuiltinBody id={id} />
      {(id === "title" || id === "subtitle") && ctl.textKeyOf(id) && (
        <MakeOwnScreenText which={id === "title" ? "title" : "description"} euiKey={ctl.textKeyOf(id)!} own={id === "title" ? ctl.model.title !== "" : ctl.model.descriptionSet} />
      )}
    </>
  );
}
