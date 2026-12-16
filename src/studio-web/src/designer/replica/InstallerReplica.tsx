import { useStyles } from "./styles";
import { EnvProvider, makeEnv } from "./env";
import { paletteVars } from "./palette";
import { Footer, ScreenBody } from "./screens";
import { windowTitle } from "./strings";
import type { InstallerReplicaProps } from "./types";

/** A picture of the native installer window: 640x480 client area plus a title bar, scaled by `zoom`. See index.ts for the contract. */
export function InstallerReplica(props: InstallerReplicaProps) {
  const s = useStyles();
  const zoom = props.zoom ?? 1;
  const lang = props.lang ?? "en";
  const dark = props.dark === true;
  const env = makeEnv(props);
  return (
    <EnvProvider value={env}>
      <div className={s.outer} style={{ width: 640 * zoom, height: 512 * zoom, direction: "ltr" }} data-replica-outer="">
        <div
          className={s.root}
          dir={lang === "he" ? "rtl" : "ltr"}
          lang={lang}
          data-replica-root=""
          data-theme={dark ? "dark" : "light"}
          data-screen={props.screen.screen}
          // Physical and alignment properties are inline: the Studio language (Griffel) flips class rules, and the window follows the canvas language only.
          style={{ ...paletteVars(dark, props.accent), left: 0, right: "auto", textAlign: "start", transformOrigin: "top left", transform: zoom === 1 ? undefined : `scale(${zoom})` }}
        >
          <div className={s.titleBar} data-replica-titlebar="">
            <span className={s.titleIcon} aria-hidden="true" />
            <span className={s.titleText}>{windowTitle(lang, props.product.name)}</span>
            <span className={s.titleGlyphs} aria-hidden="true">
              <span>{"\u2013"}</span>
              <span>{"\u25A1"}</span>
              <span>{"\u2715"}</span>
            </span>
          </div>
          <div className={s.client} data-replica-client="">
            <ScreenBody />
            <Footer />
          </div>
        </div>
      </div>
    </EnvProvider>
  );
}
