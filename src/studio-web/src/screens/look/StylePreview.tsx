// Small pictures of the three installer styles. "Modern" is the real replica of the screen designer (the same components), scaled down;
// "Classic" and "None" are drawn here, because the replica only knows the modern window. The window pictures are fixed: they are a picture of another application.
import { makeStyles, tokens } from "@fluentui/react-components";
import { useMemo } from "react";
import { InstallerReplica } from "../../designer/replica";
import { readScreenModel } from "../experience/blocks";

const W = 160;
const H = 128;
const ZOOM = W / 640;

const useStyles = makeStyles({
  pair: { display: "flex", gap: "8px" },
  frame: { position: "relative", width: `${W}px`, height: `${H}px`, borderRadius: "4px", overflow: "hidden", boxShadow: `0 0 0 1px ${tokens.colorNeutralStroke2}`, flexShrink: 0 },
  // Windows Installer dialog, always light.
  classic: { backgroundColor: "#F0F0F0", color: "#1A1A1A", fontSize: "7px", fontFamily: "Tahoma, Segoe UI, sans-serif" },
  titleBar: { height: "12px", backgroundColor: "#FFFFFF", borderBottom: "1px solid #D0D0D0", display: "flex", alignItems: "center", paddingInline: "4px" },
  banner: { height: "34px", backgroundColor: "#FFFFFF", borderBottom: "1px solid #D0D0D0", padding: "5px 8px", display: "flex", flexDirection: "column", gap: "3px" },
  bannerTitle: { height: "5px", width: "55%", backgroundColor: "#1A1A1A", borderRadius: "1px" },
  line: { height: "3px", backgroundColor: "#9A9A9A", borderRadius: "1px", marginBlock: "4px" },
  body: { padding: "8px" },
  footer: { position: "absolute", insetInline: 0, bottom: 0, height: "26px", borderTop: "1px solid #D0D0D0", display: "flex", justifyContent: "flex-end", gap: "5px", alignItems: "center", paddingInline: "8px" },
  button: { width: "34px", height: "12px", border: "1px solid #8A8A8A", backgroundColor: "#E1E1E1", borderRadius: "1px" },
  none: { backgroundColor: "#F3F3F3" },
  noneBody: { padding: "40px 14px 0" },
  track: { height: "6px", borderRadius: "3px", backgroundColor: "#D1D1D1", overflow: "hidden", marginTop: "8px" },
  fill: { width: "55%", height: "6px", backgroundColor: "#0F6CBD" },
  noneLine: { height: "5px", width: "45%", backgroundColor: "#1A1A1A", borderRadius: "1px" },
});

/** The welcome screen of the modern installer, scaled to a thumbnail. */
function ModernThumb({ dark, product, accent }: { dark: boolean; product: { name: string; version: string }; accent: string | undefined }) {
  const styles = useStyles();
  const screen = useMemo(() => readScreenModel({}, "welcome"), []);
  return (
    <div className={styles.frame} data-style-sample={dark ? "modern-dark" : "modern-light"}>
      <InstallerReplica screen={screen} product={product} lang="en" dark={dark} accent={accent} zoom={ZOOM} />
    </div>
  );
}

/** What a style looks like: pictures that the radio of the style carries. Hidden from assistive technology (the text next to them says the same). */
export function StylePreview({ style, product, accent }: { style: "modern" | "classic" | "none"; product: { name: string; version: string }; accent: string | undefined }) {
  const styles = useStyles();
  if (style === "modern") {
    return (
      <div className={styles.pair} aria-hidden="true">
        <ModernThumb dark={false} product={product} accent={accent} />
        <ModernThumb dark product={product} accent={accent} />
      </div>
    );
  }
  if (style === "classic") {
    return (
      <div className={styles.pair} aria-hidden="true">
        <div className={`${styles.frame} ${styles.classic}`} data-style-sample="classic">
          <div className={styles.titleBar} />
          <div className={styles.banner}>
            <div className={styles.bannerTitle} />
            <div className={styles.line} style={{ width: "70%" }} />
          </div>
          <div className={styles.body}>
            <div className={styles.line} />
            <div className={styles.line} style={{ width: "85%" }} />
            <div className={styles.line} style={{ width: "60%" }} />
          </div>
          <div className={styles.footer}>
            <span className={styles.button} />
            <span className={styles.button} />
            <span className={styles.button} />
          </div>
        </div>
      </div>
    );
  }
  return (
    <div className={styles.pair} aria-hidden="true">
      <div className={`${styles.frame} ${styles.none}`} data-style-sample="none">
        <div className={styles.titleBar} />
        <div className={styles.noneBody}>
          <div className={styles.noneLine} />
          <div className={styles.track}>
            <div className={styles.fill} />
          </div>
        </div>
      </div>
    </div>
  );
}

/** The ready and progress screens with the accent color, so the color is seen where it is used. */
export function AccentPreview({ product, accent }: { product: { name: string; version: string }; accent: string | undefined }) {
  const styles = useStyles();
  const ready = useMemo(() => readScreenModel({}, "ready"), []);
  const progress = useMemo(() => readScreenModel({}, "progress"), []);
  return (
    <div className={styles.pair} aria-hidden="true" data-accent-sample="">
      <div className={styles.frame}>
        <InstallerReplica screen={ready} product={product} lang="en" accent={accent} zoom={ZOOM} />
      </div>
      <div className={styles.frame}>
        <InstallerReplica screen={progress} product={product} lang="en" accent={accent} zoom={ZOOM} />
      </div>
    </div>
  );
}
