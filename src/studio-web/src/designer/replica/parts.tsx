// Visuals of the standard-screen parts. A standard screen is always drawn from its parts in a flowing list, so the built-in layout and an edited layout
// look the same. The sizes are the sizes the native UI gives the parts (Ui.cpp PartHeight / DrawBlockPart; see "Native parity work" in docs/ui-blocks.md).
import { mergeClasses } from "@fluentui/react-components";
import { Fragment, type CSSProperties } from "react";
import type { PartName } from "../../screens/experience/blocks";
import { Button, CheckRow, Ltr, Mn } from "./bits";
import { useEnv, type Env } from "./env";
import { useStyles } from "./styles";
import { screenTexts } from "./texts";

/** The box is 236 high; the part is 240 (the accept checkbox sits 12 below the box, as on the built-in screen). */
export const LICENSE_H = 236;
export const LICENSE_PART_H = 240;
export const FOLDER_PICKER_H = 72;
export const PROGRESS_STATUS_H = 78;
export const PROGRESS_BAR_H = 44;
/** Only the restart note; the part is 0 high without it. */
export const RESULT_MESSAGE_H = 32;
export const PATH_ERROR_H = 22;
export const ERROR_DETAILS_H = 280;
export const MAINT_H = 180;

export function LicenseBox({ style }: { style?: CSSProperties }) {
  const { props, S } = useEnv();
  const s = useStyles();
  const text = props.product.license;
  return (
    <div className={s.licenseBox} style={style}>
      {text ? (
        text
      ) : (
        <div role="img" aria-label={S.licenseMissing}>
          {[96, 100, 88, 100, 72, 0, 100, 94, 100, 60].map((w, i) => (
            <div key={i} className={s.skeleton} style={w === 0 ? { visibility: "hidden" } : { width: `${w}%` }} />
          ))}
        </div>
      )}
    </div>
  );
}

export function FolderPicker() {
  const { S, installDir, props } = useEnv();
  const s = useStyles();
  const problem = props.pathError ? { empty: S.folderEmpty, relative: S.folderRelative, invalid: S.folderInvalid, tooLong: S.folderLong }[props.pathError] : undefined;
  return (
    <div style={{ position: "relative" }}>
      <div className={s.semi13} style={{ height: 24, lineHeight: "24px" }} data-edit="str:Eui.FolderLabel">
        {S.folderLabel}
      </div>
      <div className={s.ctlRow} style={{ marginTop: 8, gap: 12 }}>
        <div className={mergeClasses(s.frame, s.frame36)}>
          <Ltr>{installDir}</Ltr>
        </div>
        <Button text={<Mn text={S.browse} />} style={{ position: "relative", width: 100, height: 36, flexShrink: 0 }} kind="browse" />
      </div>
      {problem && (
        <div className={s.dim12} style={{ position: "absolute", insetInlineStart: 0, top: 78, width: "100%", height: 40, color: "var(--ir-error)" }} data-path-error="">
          {problem}
        </div>
      )}
    </div>
  );
}

export function DiskSpace() {
  const { S } = useEnv();
  const s = useStyles();
  return <div className={s.dim12}>{S.diskFree.replace("%1", "120.0 GB")}</div>;
}

export function MaintButton({ title, desc, keys, style }: { title: string; desc: string; keys: [string, string]; style: CSSProperties }) {
  const s = useStyles();
  return (
    <div className={s.bigBtn} style={style}>
      <div className={s.bigHead} data-edit={`str:Eui.${keys[0]}`}>
        <Mn text={title} />
      </div>
      <div className={s.bigDesc} data-edit={`str:Eui.${keys[1]}`}>{desc}</div>
    </div>
  );
}

export function ProgressBar({ style }: { style?: CSSProperties }) {
  const { props } = useEnv();
  const s = useStyles();
  const pct = Math.max(0, Math.min(100, props.progress ?? 42));
  return (
    <div className={s.barTrack} style={{ position: "relative", ...style }}>
      <div className={s.barFill} style={{ width: `${pct}%`, minWidth: pct > 0 ? 8 : 0 }} />
    </div>
  );
}

/** The ready screen's summary: a dim caption above each value, then the administrator note. Its height comes from the content (native `PartHeight`): 20 + value + 16 per pair, no gap after the last item. */
export function Summary() {
  const { S, props, installDir, ex } = useEnv();
  const s = useStyles();
  const action = props.action ?? "install";
  const admin = props.needsElevation ?? true;
  const install = action === "install";
  return (
    <div data-part-look="summary">
      <div className={s.dim12} style={{ height: 20, lineHeight: "20px" }} data-edit="str:Eui.ReadyProduct">
        {S.readyProduct}
      </div>
      <div className={s.semi15} style={{ lineHeight: "20px", marginBottom: install || admin ? 16 : 0 }}>
        <bdi>{ex("[ProductName] [ProductVersion]")}</bdi>
      </div>
      {install && (
        <>
          <div className={s.dim12} style={{ height: 20, lineHeight: "20px" }} data-edit="str:Eui.ReadyFolder">
            {S.readyFolder}
          </div>
          <div className={s.t15} style={{ lineHeight: "20px", marginBottom: admin ? 16 : 0, overflowWrap: "anywhere" }}>
            <Ltr>{installDir}</Ltr>
          </div>
        </>
      )}
      {admin && (
        <div className={s.dim13} style={{ lineHeight: "18px" }} data-edit="str:Eui.ReadyAdmin">
          {S.readyAdmin}
        </div>
      )}
    </div>
  );
}

/**
 * True when the native UI gives the part no height and draws nothing (such a block takes no room, not even the 8 gap):
 * `resultMessage` without a restart note, `launchApp` unless the project sets `ui.launchAfterInstall`, `upgradeNotice` unless this is an upgrade and the project replaced the welcome text (the hero shows it otherwise).
 */
export function partIsEmpty(part: PartName | undefined, env: Env): boolean {
  switch (part) {
    case "resultMessage":
      return !(env.props.restartNote === true && env.screen.screen === "finish");
    case "upgradeNotice":
      return !(env.props.oldVersion !== undefined && env.screen.screen === "welcome" && env.screen.descriptionSet === true);
    case "launchApp":
      return env.props.launchApp !== true;
    // The welcome hero: a line without a text takes no room (the native part is 0 high).
    case "subtitle":
      return env.screen.screen !== "welcome" || screenTexts(env).sub === "";
    case "logo":
    case "title":
    case "hint":
      return env.screen.screen !== "welcome";
    default:
      return false;
  }
}

/** Content of a part. */
export function PartBody({ part }: { part: PartName | undefined }) {
  const env = useEnv();
  const { S, props, screen } = env;
  const s = useStyles();
  switch (part) {
    case "licenseText":
      return (
        <div style={{ height: LICENSE_PART_H }}>
          <LicenseBox style={{ height: LICENSE_H }} />
        </div>
      );
    case "licenseAccept":
      return (
        <div style={{ height: 32, display: "flex", alignItems: "center" }}>
          <CheckRow label={<Mn text={S.licenseAccept} />} dataEdit="str:Eui.LicenseAccept" />
        </div>
      );
    case "folderPicker":
      return (
        <div style={{ height: FOLDER_PICKER_H + (props.pathError ? PATH_ERROR_H : 0) }}>
          <FolderPicker />
        </div>
      );
    case "diskSpace":
      return <DiskSpace />;
    case "summary":
      return <Summary />;
    case "progressBar":
      return (
        <div style={{ height: PROGRESS_BAR_H }}>
          <ProgressBar style={{ width: "100%" }} />
          <div className={s.dim13} style={{ marginTop: 12 }}>{`${props.progress ?? 42}%`}</div>
        </div>
      );
    case "progressStatus":
      return (
        <div style={{ height: PROGRESS_STATUS_H }}>
          <div style={{ fontSize: 16, fontWeight: 600, height: 32 }} data-edit="str:Eui.ProgressPrepare">{S.progressPrepare}</div>
          <div className={s.dim12} style={{ height: 22 }} />
        </div>
      );
    case "resultMessage":
      return (
        <div className={s.t14} style={{ height: RESULT_MESSAGE_H }} data-restart-note="" data-edit="str:Eui.DoneReboot">
          {S.doneReboot}
        </div>
      );
    case "launchApp": {
      // The object form of ui.launchAfterInstall: its own text (edited at that key) and whether the box starts ticked.
      const own = props.launchText !== undefined && props.launchText !== "";
      return <CheckRow label={own ? env.ex(props.launchText!) : S.launchApp} on={props.launchChecked !== false} dataEdit={own ? "launchText" : "str:Eui.Launch"} />;
    }
    case "logo":
      return (
        <div style={{ height: 72, position: "relative" }}>
          {props.product.logoUrl ? (
            <img className={s.logo} src={props.product.logoUrl} alt="" style={{ insetInlineStart: 0, top: 0 }} data-fixed="logo" />
          ) : (
            <div className={s.logoSquare} style={{ insetInlineStart: 0, top: 0 }} aria-hidden="true" data-fixed="logo">
              {(props.product.name.trim()[0] ?? "I").toUpperCase()}
            </div>
          )}
        </div>
      );
    case "title":
      return (
        <div className={s.welcomeTitle} data-edit="title">
          {screenTexts(env).title}
        </div>
      );
    case "subtitle":
      return (
        <div className={s.t15} data-edit="description">
          {screenTexts(env).sub}
        </div>
      );
    case "hint":
      return (
        <div className={s.dim13} data-edit="str:Eui.WelcomeHint">
          {S.welcomeHint}
        </div>
      );
    case "maintenanceOptions":
      return (
        <div style={{ height: MAINT_H, display: "flex", flexDirection: "column", gap: 12 }}>
          <MaintButton title={S.maintRepair} desc={S.maintRepairDesc} keys={["MaintRepair", "MaintRepairDesc"]} style={{ position: "relative", width: "100%" }} />
          <MaintButton title={S.maintRemove} desc={S.maintRemoveDesc} keys={["MaintRemove", "MaintRemoveDesc"]} style={{ position: "relative", width: "100%" }} />
        </div>
      );
    case "errorDetails":
      return (
        <div style={{ height: ERROR_DETAILS_H }}>
          <div className={s.errCode} style={{ height: 24, marginBottom: 8 }} data-edit="str:Eui.FailCode">
            {S.failCode}
          </div>
          <div className={s.detailCard} style={{ position: "relative", height: 248 }}>
            {props.errorText ? props.errorText : <span data-edit="str:Eui.FailNoDetail">{S.failNoDetail}</span>}
          </div>
        </div>
      );
    case "logLink":
      return <Button text={<Mn text={S.copyDetails} />} style={{ position: "relative", width: 148 }} kind="copy" extra={{ "data-edit": "str:Eui.CopyDetails" }} />;
    case "upgradeNotice":
      return <div className={s.t14} data-edit="str:Eui.UpgradeText">{S.upgradeText}</div>;
    default:
      return <Fragment />;
  }
}
