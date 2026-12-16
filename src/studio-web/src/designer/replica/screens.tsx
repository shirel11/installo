// Frame pieces and the layout of the nine standard screens and of custom pages. Every screen is a header, an optional card and a host that flows
// the blocks (for a standard screen that has no blocks of its own: its built-in parts), so editing a screen never changes how it looks.
import { Fragment, useLayoutEffect, useRef, useState, type CSSProperties } from "react";
import { SCREEN_CARD } from "../../screens/experience/blocks";
import { defaultStandard, type ButtonItem, type StdButton } from "../../screens/experience/buttons";
import type { BuiltIn } from "../../screens/experience/flow";
import { Button, Mn } from "./bits";
import { BlockList } from "./blocks";
import { Wrap, abs, useEnv } from "./env";
import { useStyles } from "./styles";
import { screenTexts } from "./texts";
import type { ReplicaScreen } from "./types";

const FINISH_SCREENS: readonly string[] = ["finish", "fail", "cancel"];

export { screenTexts };

/** Where the blocks of a screen start (DIPs in the 640x480 client). Mirrors docs/ui-blocks.md "Native parity work". */
interface Frame {
  x: number;
  y: number;
  w: number;
  h: number;
  padTop: number;
  padStart: number;
  innerW: number;
}
const CARD_FRAME: Frame = { x: 26, y: 98, w: 588, h: 300, padTop: 12, padStart: 14, innerW: 540 };
const plain = (x: number, y: number, w: number, h: number): Frame => ({ x, y, w, h, padTop: 0, padStart: 0, innerW: w });
const FRAMES: Record<BuiltIn | "custom", Frame> = {
  custom: CARD_FRAME,
  welcome: plain(32, 48, 576, 356),
  license: { x: 24, y: 96, w: 592, h: 304, padTop: 12, padStart: 12, innerW: 568 },
  folder: plain(40, 118, 560, 282),
  ready: plain(32, 130, 576, 270),
  progress: plain(32, 150, 576, 250),
  finish: plain(32, 120, 576, 280),
  maint: plain(32, 120, 576, 280),
  fail: plain(32, 120, 576, 280),
  cancel: plain(32, 120, 576, 280),
};
export function frameOf(screen: ReplicaScreen): Frame {
  const card = screen.card ?? true;
  if (screen.screen === "custom") return CARD_FRAME;
  return card && !SCREEN_CARD[screen.screen] ? CARD_FRAME : FRAMES[screen.screen];
}

function StatusIcon({ ok }: { ok: boolean }) {
  const s = useStyles();
  return (
    <div className={s.statusIcon} style={{ insetInlineStart: 32, backgroundColor: ok ? "var(--ir-success)" : "var(--ir-error)" }} data-status={ok ? "ok" : "fail"} data-fixed="status" data-builtin="status" aria-hidden="true">
      <svg width="40" height="40" viewBox="0 0 40 40">
        <path d={ok ? "M11.2 20.8 17.6 27.2 29.6 13.6" : "M12.8 12.8 27.2 27.2M27.2 12.8 12.8 27.2"} fill="none" stroke="var(--ir-status-glyph)" strokeWidth="3" />
      </svg>
    </div>
  );
}

export function Header({ title, sub, x }: { title: string; sub: string; x: number }) {
  const s = useStyles();
  const w = 640 - x - 32;
  return (
    <>
      <div className={s.title} style={abs(x, 24, w, 30)} data-edit="title" data-builtin="title">
        {title}
      </div>
      <div className={s.sub} style={abs(x, 58, w, 18)} data-edit="description" data-builtin="subtitle">
        {sub}
      </div>
    </>
  );
}

/**
 * The big first page as ONE vertical flow (the rule of docs/ui-blocks.md): the hero (the parts logo, title, subtitle and hint) and the blocks are items of
 * the same list, 8 apart, and the manufacturer line stays fixed at the bottom. Nothing has a fixed y, so a long text or an added block pushes what follows
 * and never overlaps it; when the flow is more than the room, the area scrolls. A flow that opens with an input or a button moves down until that input
 * starts at y 96, below the glass band of the window (rule 6).
 */
function WelcomeFlow({ hostKey }: { hostKey: string }) {
  const env = useEnv();
  const { props, screen } = env;
  const s = useStyles();
  const p = props.product;
  const zoom = props.zoom ?? 1;
  const inner = useRef<HTMLDivElement>(null);
  const [pad, setPad] = useState(0);
  useLayoutEffect(() => {
    const box = inner.current;
    if (!box) return;
    const top = box.getBoundingClientRect();
    // No layout (a detached tree, jsdom): nothing to measure.
    if (top.height === 0) return;
    // Only the top level counts, as in the native layout.
    const first = Array.from(box.children).find((c) => /^(field|action)$/.test(c.getAttribute("data-block-kind") ?? ""));
    // y of the flow start is 48; the first input sits "rel" below it with the current shift included.
    const rel = first ? (first.getBoundingClientRect().top - top.top) / zoom - pad : 0;
    setPad(first ? Math.max(0, Math.round(96 - (48 + rel))) : 0);
  });
  return (
    <div className={s.flowCol} style={abs(32, 48, 576, 356)} data-replica-flow="">
      <div className={s.flowHost} style={{ minHeight: props.ghostParts === true ? 40 : 0 }} data-drop-container={hostKey} data-replica-host="">
        <div ref={inner} className={s.flowInner} style={{ paddingTop: pad }} data-welcome-shift={pad > 0 ? pad : undefined}>
          <BlockList nodes={screen.nodes} containerKey={hostKey} depth={0} />
        </div>
      </div>
      {p.manufacturer && (
        <div className={s.dim12} style={{ marginTop: "auto", paddingTop: 8, height: 32, flexShrink: 0 }} data-fixed="manufacturer" data-builtin="manufacturer">
          {p.manufacturer}
        </div>
      )}
    </div>
  );
}
/** Content between the title bar and the footer. */
export function ScreenBody() {
  const env = useEnv();
  const { screen } = env;
  const s = useStyles();
  const { title, sub } = screenTexts(env);
  const status = FINISH_SCREENS.includes(screen.screen);
  const key = screen.blocksPath.join(".");
  const card = screen.screen === "custom" ? (screen.card ?? true) : (screen.card ?? SCREEN_CARD[screen.screen]);
  const f = frameOf(screen);
  const style: CSSProperties = { insetInlineStart: f.x, top: f.y, width: f.w, height: f.h, paddingTop: f.padTop, paddingInlineStart: f.padStart };
  return (
    <>
      {status && <StatusIcon ok={screen.screen !== "fail"} />}
      {screen.screen === "welcome" ? <WelcomeFlow hostKey={key} /> : <Header title={title} sub={sub} x={status ? 88 : 32} />}
      {card && <div className={s.card} data-fixed="card" />}
      {screen.screen !== "welcome" && (
        <div className={s.host} style={style} data-drop-container={key} data-replica-host="">
          <div className={s.hostInner} style={{ width: f.innerW }}>
            <BlockList nodes={screen.nodes} containerKey={key} depth={0} />
          </div>
        </div>
      )}
    </>
  );
}

// ---------------------------------------------------------------- footer

/** Width of a footer button: the standard ones are 104, a custom one grows with its text. */
function widthOf(item: ButtonItem, label: string): number {
  if (item.std) return 104;
  return Math.min(224, Math.max(104, label.length * 8 + 32));
}

/** The built-in text of the three standard buttons of the screen (with the `&` mnemonic marker). */
export function standardLabels(env: ReturnType<typeof useEnv>): Record<StdButton, string> {
  const { screen, props, S } = env;
  const kind = screen.screen;
  const action = props.action ?? "install";
  const final = kind === "ready" || props.finalPage === true;
  const next = final ? (action === "repair" ? S.repair : action === "remove" ? S.remove : S.install) : FINISH_SCREENS.includes(kind) ? S.finish : S.next;
  return { back: S.back, next, cancel: S.cancel };
}

/** The footer rectangle with the buttons, following the rules of ShowPage() in Ui.cpp and the `buttons:` list of docs/ui-blocks.md. */
export function Footer() {
  const env = useEnv();
  const { screen, props, S, ex } = env;
  const s = useStyles();
  const kind = screen.screen;
  const stdText = standardLabels(env);

  // The written list, or the default set the flow gives this screen.
  const written = screen.buttons && screen.buttons.some((b) => !b.virtual) ? screen.buttons : undefined;
  const items: ButtonItem[] =
    written ??
    defaultStandard({ screen: kind, first: props.first, cancelVisible: props.cancelVisible }).map((b, i) => ({
      key: `${screen.blocksPath.slice(0, -1).join(".")}.buttons.${i}`,
      path: [...screen.blocksPath.slice(0, -1), "buttons", i],
      index: i,
      virtual: true,
      std: b,
      id: b,
      text: "",
      hidden: false,
      side: "end" as const,
      style: "default" as const,
      when: "",
      raw: { button: b },
    }));

  const logNode = screen.nodes.find((n) => n.kind === "part" && n.part === "logLink");
  const copy = kind === "fail" && logNode !== undefined;
  const copyW = 148;

  const shown = items.filter((i) => props.showHiddenButtons === true || !i.hidden);
  const labelOf = (i: ButtonItem) => (i.std ? (i.text ? ex(i.text) : stdText[i.std]) : ex(i.text || i.id));
  const startItems = shown.filter((i) => !i.std && i.side === "start");
  const endItems = shown.filter((i) => i.std || i.side !== "start");
  const place = new Map<string, number>();
  let sx = 24 + (copy ? copyW + 8 : 0);
  for (const i of startItems) {
    place.set(i.key, sx);
    sx += widthOf(i, labelOf(i)) + 8;
  }
  let ex2 = 640 - 24;
  for (const i of [...endItems].reverse()) {
    const w = widthOf(i, labelOf(i));
    ex2 -= w;
    place.set(i.key, ex2);
    ex2 -= 8;
  }
  const hook = props.renderButton;
  return (
    <div className={s.footer} data-replica-footer="">
      {copy && logNode && (
        <Wrap node={logNode} containerKey={screen.blocksPath.join(".")} depth={0} style={{ position: "absolute", insetInlineStart: 24, top: 15, width: copyW, height: 32 }}>
          <Button text={<Mn text={S.copyDetails} />} style={{ position: "relative", width: copyW }} kind="copy" x={24} extra={{ "data-edit": "str:Eui.CopyDetails" }} />
        </Wrap>
      )}
      {shown.map((i) => {
        const label = labelOf(i);
        const primary = i.std ? i.std === "next" : i.style === "primary";
        const element = (
          <Button
            key={i.key}
            text={<Mn text={label} />}
            style={{ insetInlineStart: place.get(i.key), top: 15, width: widthOf(i, label) }}
            primary={primary}
            link={!i.std && i.style === "link"}
            ghost={i.hidden}
            kind={i.std ?? "custom"}
            extra={{ "data-edit": "button", "data-button-path": i.key, "data-button-id": i.id, "data-hidden": i.hidden ? "true" : undefined, "data-virtual": i.virtual ? "true" : undefined }}
          />
        );
        return hook ? <Fragment key={i.key}>{hook({ item: i, element, label })}</Fragment> : element;
      })}
    </div>
  );
}
