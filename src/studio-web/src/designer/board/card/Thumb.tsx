// A small live picture of a screen: the replica of the designer, scaled down. It is drawn only when the card is on screen.
import { makeStyles, tokens } from "@fluentui/react-components";
import { useEffect, useMemo, useRef, useState } from "react";
import { str } from "../../../doc/model";
import { modelOf } from "../../../screens/experience/board";
import { readPages } from "../../../screens/experience/flow";
import { getIn } from "../../../screens/steps/model";
import { useStudio } from "../../../state/context";
import { projectLanguages } from "../../seed";
import { InstallerReplica } from "../../replica";
import { resolveTextKeys } from "../../textKeys";
import { kindIcon } from "./kindIcon";

/** The replica is 640 x 512 at full size; this scale makes it fit the card (154 x 123). */
const ZOOM = 0.24;

const useStyles = makeStyles({
  frame: {
    position: "relative",
    flex: "1 1 0",
    minHeight: 0,
    display: "flex",
    alignItems: "center",
    justifyContent: "center",
    overflow: "hidden",
    borderRadius: tokens.borderRadiusMedium,
    backgroundColor: tokens.colorNeutralBackground3,
    pointerEvents: "none",
  },
  // The replica draws its own window; it is a picture, never a control.
  picture: { pointerEvents: "none", userSelect: "none", lineHeight: 0 },
  tile: { color: tokens.colorNeutralForeground3, "& svg": { width: "40px", height: "40px" } },
});

/** The replica of the screen of `screenKey`, or a plain icon tile while it is off screen and for the screens that have no picture (features). */
export function Thumb({ screenKey, raw }: { screenKey: string; raw: Record<string, unknown> }) {
  const styles = useStyles();
  const { theme } = useStudio();
  const ref = useRef<HTMLDivElement>(null);
  // Without IntersectionObserver (tests, old browsers) the picture is drawn at once.
  const [seen, setSeen] = useState(() => typeof IntersectionObserver === "undefined");
  useEffect(() => {
    const el = ref.current;
    if (seen || !el) return;
    const io = new IntersectionObserver((entries) => entries.some((e) => e.isIntersecting) && setSeen(true));
    io.observe(el);
    return () => io.disconnect();
  }, [seen]);

  const model = useMemo(() => modelOf(screenKey, raw, readPages(raw)), [screenKey, raw]);
  return (
    <div className={styles.frame} ref={ref} aria-hidden="true" data-board-thumb={model && seen ? "replica" : "tile"}>
      {model && seen ? <Picture raw={raw} model={model} dark={theme.kind === "dark"} /> : <span className={styles.tile}>{kindIcon(screenKey)}</span>}
    </div>
  );
}

function Picture({ raw, model, dark }: { raw: Record<string, unknown>; model: NonNullable<ReturnType<typeof modelOf>>; dark: boolean }) {
  const styles = useStyles();
  const get = (p: (string | number)[]) => getIn(raw, p);
  const lang = projectLanguages(get)[0]!.toLowerCase().startsWith("he") ? "he" : "en";
  const accent = str(getIn(raw, ["ui", "accent"]));
  const resolveText = useMemo(() => resolveTextKeys(raw.texts, lang), [raw.texts, lang]);
  const product = { name: str(getIn(raw, ["product", "name"])) || "Setup", version: str(getIn(raw, ["product", "version"])) || "1.0.0", manufacturer: str(getIn(raw, ["product", "manufacturer"])) || undefined };
  return (
    <div className={styles.picture}>
      <InstallerReplica screen={model} product={product} lang={lang} dark={dark} accent={/^#[0-9a-fA-F]{6}$/.test(accent) ? accent : undefined} zoom={ZOOM} resolveText={resolveText} />
    </div>
  );
}
