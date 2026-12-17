import { Button, ToggleButton, Tooltip, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { ArrowCounterclockwise16Regular, ArrowRedo16Regular, Flash12Filled, ArrowUndo16Regular, Open16Regular, WeatherMoon16Regular, WeatherSunny16Regular, ZoomFit16Regular } from "@fluentui/react-icons";
import { useDraggable } from "@dnd-kit/core";
import {
  cloneElement,
  useMemo,
  useCallback,
  useEffect,
  useLayoutEffect,
  useRef,
  useState,
  type CSSProperties,
  type KeyboardEvent,
  type MouseEvent,
  type PointerEvent,
  type ReactElement,
} from "react";
import { InstallerReplica, type BlockRenderInfo, type ButtonRenderInfo, type ReplicaLang } from "./replica";
import { IconButton } from "../components";
import { str } from "../doc/model";
import { useStudio, useT } from "../state/context";
import { findNode, flatten, locate, type BlockNode } from "../screens/experience/blocks";
import { flowOf, inFlow } from "../screens/experience/flow";
import { ruleCounts } from "../screens/experience/actions";
import { isolateRuns, stripIsolates } from "./replica";
import { imagePath, useImages } from "./useImages";
import { useDrag } from "./dragContext";
import { resolveTextKeys, textIn, translationPath, wholeKey } from "./textKeys";
import { ButtonBar, ButtonShell } from "./ButtonShell";
import { InlineEditor } from "./InlineEditor";
import { resolveEdit, type EditSpec } from "./inlineEdit";
import type { ButtonItem } from "../screens/experience/buttons";
import { useNames } from "./names";
import { listenForPreview } from "./previewBus";
import { RealPreview } from "./RealPreview";
import { TryIt } from "./TryIt";
import { SelectionBar } from "./SelectionBar";
import { BLOCK_ID } from "./types";
import { builtinOf } from "./builtinParts";
import { LAUNCH_PATH, readLaunch } from "./launch";
import { useController } from "./useController";
import { hiddenIn } from "./whenEval";

/** Space around the window on the surface, on every side. The selection bar goes into it or flips inside the window, so a small margin is enough. */
const PAD = 12;
const RING = "#0B5CAD";
const HALO = "#FFFFFF";

const useStyles = makeStyles({
  // The canvas column fills the height of the workspace: the surface takes what the toolbar and the hint leave, and scrolls inside.
  root: { display: "flex", flexDirection: "column", gap: "6px", minWidth: 0, minHeight: 0, height: "100%" },
  top: { display: "flex", alignItems: "center", gap: "4px 12px", flexWrap: "wrap", flexShrink: 0 },
  group: { display: "flex", alignItems: "center", gap: "4px" },
  // The text toggles of the toolbar are as wide as their text, so the whole toolbar fits one line of the canvas column.
  toggle: { minWidth: "unset" },
  // The neutral surface the replica sits on. Blocks are drawn by the replica; everything here is Studio chrome.
  scroller: {
    display: "flex",
    // The height comes from the workspace (not from the content), so "Fit" has something to fit into.
    flex: "1 1 0",
    minHeight: "160px",
    overflow: "auto",
    backgroundColor: tokens.colorNeutralBackground3,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusMedium,
    outline: "none",
    userSelect: "none",
    ":focus-visible": { outline: `2px solid ${tokens.colorStrokeFocus2}`, outlineOffset: "-2px" },
  },
  content: { position: "relative", margin: "auto", padding: `${PAD}px`, flexShrink: 0 },
  replica: {
    boxShadow: "none",
    outline: `1px solid ${tokens.colorNeutralStroke1}`,
    "& [data-block-path]": { cursor: "default" },
    // The selection ring (the overlay below) is the focus ring: no second outline on the element itself.
    '& [data-block-path]:focus': { outline: "none" },
    "& [data-dragging='true']": { opacity: 0.35 },
    // An empty list is a target at least 40px tall (the overlay draws it).
    "& [data-drop-container]:empty": { minHeight: "40px" },
  },
  overlay: { position: "absolute", inset: 0, pointerEvents: "none", overflow: "visible" },
  hover: { position: "absolute", outline: `1px solid ${tokens.colorBrandStroke1}`, pointerEvents: "none" },
  keyBadge: {
    position: "absolute",
    maxWidth: "260px",
    overflow: "hidden",
    textOverflow: "ellipsis",
    whiteSpace: "nowrap",
    padding: "0 6px",
    height: "18px",
    lineHeight: "18px",
    fontSize: "11px",
    color: tokens.colorNeutralForeground1,
    backgroundColor: tokens.colorNeutralBackground1,
    border: `1px solid ${tokens.colorNeutralStroke1}`,
    borderRadius: "9px",
    pointerEvents: "none",
    zIndex: 3,
  },
  // Studio chrome, not part of the installer look: the number of action rules that involve an element.
  actionsBadge: {
    position: "absolute",
    display: "inline-flex",
    alignItems: "center",
    gap: "2px",
    height: "16px",
    padding: "0 5px",
    fontSize: "10px",
    lineHeight: "16px",
    fontWeight: 600,
    color: tokens.colorNeutralForegroundOnBrand,
    backgroundColor: tokens.colorBrandBackground,
    border: `1px solid ${HALO}`,
    borderRadius: "8px",
    pointerEvents: "none",
    zIndex: 3,
  },
  hoverChip: {
    position: "absolute",
    insetBlockEnd: "100%",
    insetInlineStart: "-1px",
    maxWidth: "240px",
    overflow: "hidden",
    textOverflow: "ellipsis",
    whiteSpace: "nowrap",
    padding: "0 6px",
    height: "18px",
    lineHeight: "18px",
    fontSize: "11px",
    color: tokens.colorNeutralForegroundOnBrand,
    backgroundColor: tokens.colorBrandBackground,
    opacity: 0.85,
    borderRadius: "3px 3px 0 0",
  },
  // Two colors, so the ring shows on the light and on the dark replica whatever the Studio theme is: a dark blue line (6:1 on white, 3:1 on the dark window) and a white halo around it.
  selected: { position: "absolute", outline: `2px solid ${RING}`, outlineOffset: "0", boxShadow: `0 0 0 4px ${HALO}, inset 0 0 0 1px ${HALO}`, pointerEvents: "none" },
  line: { position: "absolute", height: "2px", backgroundColor: tokens.colorBrandBackground, pointerEvents: "none", zIndex: 2 },
  dot: { position: "absolute", top: "-2px", width: "6px", height: "6px", borderRadius: "50%", backgroundColor: tokens.colorBrandBackground },
  zone: {
    position: "absolute",
    display: "grid",
    placeItems: "center",
    boxSizing: "border-box",
    border: `1px dashed ${tokens.colorBrandStroke1}`,
    borderRadius: "4px",
    backgroundColor: tokens.colorBrandBackground2,
    color: tokens.colorBrandForeground2,
    fontSize: "12px",
    pointerEvents: "none",
    zIndex: 2,
  },
  zoneInvalid: { border: `1px dashed ${tokens.colorPaletteRedBorder2}`, backgroundColor: tokens.colorPaletteRedBackground1, color: tokens.colorPaletteRedForeground1 },
  zoneIdle: { border: `1px dashed ${tokens.colorNeutralStroke1}`, backgroundColor: "transparent", color: tokens.colorNeutralForeground3 },
  bottom: { display: "flex", alignItems: "center", gap: "4px", flexWrap: "wrap" },
  grow: { flexGrow: 1 },
  flowNote: { fontSize: "12px", lineHeight: "16px", paddingInline: "8px", paddingBlock: "2px", borderRadius: "10px", backgroundColor: tokens.colorNeutralBackground3, border: `1px solid ${tokens.colorNeutralStroke2}`, color: tokens.colorNeutralForeground2 },
  hint: { margin: 0, flexShrink: 0, color: tokens.colorNeutralForeground3, fontSize: "12px", lineHeight: "16px", overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" },
});

interface R {
  l: number;
  t: number;
  w: number;
  h: number;
}
interface Rects {
  sel?: R;
  hover?: R;
  /** The elements that have action rules, with their number. */
  badges: { key: string; n: number; r: R }[];
  /** Size of the content box: the bounds the floating bars stay inside. */
  w: number;
  h: number;
}
const sameBadges = (a: Rects["badges"], b: Rects["badges"]) => a.length === b.length && a.every((x, i) => x.key === b[i]!.key && x.n === b[i]!.n && sameR(x.r, b[i]!.r));
const sameR = (a?: R, b?: R) => (a === b) || (!!a && !!b && a.l === b.l && a.t === b.t && a.w === b.w && a.h === b.h);

type ZoomMode = "fit" | 1 | 1.5;

/** The replica with its chrome: hover, selection bar, drop line, in-place text editor and the options under it. */
export function Canvas() {
  const ctl = useController();
  const drag = useDrag();
  const s = useStudio();
  const t = useT();
  const names = useNames();
  const styles = useStyles();
  const { model } = ctl;
  const stageRef = ctl.stageRef;
  const contentRef = useRef<HTMLDivElement>(null);
  const lang: ReplicaLang = ctl.lang;
  const setLang = ctl.setLang;
  const [dark, setDark] = useState(s.theme.kind === "dark");
  const [zoomMode, setZoomMode] = useState<ZoomMode>("fit");
  const [fit, setFit] = useState(1);
  const [hover, setHover] = useState<string | null>(null);
  const [rects, setRects] = useState<Rects>({ badges: [], w: 0, h: 0 });
  const [editing, setEditing] = useState<{ el: HTMLElement; spec: EditSpec; label: string } | null>(null);
  const [previewOpen, setPreviewOpen] = useState(false);
  const rtl = lang === "he";
  const zoom = zoomMode === "fit" ? fit : zoomMode;
  const dragging = drag.drag !== null;
  const p = s.project.product;
  const accentRaw = s.doc.get(["ui", "accent"]);
  const accent = typeof accentRaw === "string" && /^#[0-9a-fA-F]{6}$/.test(accentRaw) ? accentRaw : undefined;
  const screenName = target_name(ctl, t);
  const textsValue = s.doc.get(["texts"]);
  const resolveText = useMemo(() => resolveTextKeys(textsValue, lang), [textsValue, lang]);
  // The logo of the welcome screen and the pictures of image blocks, read through the server.
  const assetsValue = s.doc.get(["assets"]);
  const logoPath = imagePath(str(s.doc.get(["ui", "logo"])) ?? "", assetsValue);
  const iconPath = imagePath(str(s.doc.get(["product", "icon"])) ?? "", assetsValue);
  const imagePaths = flatten(model).filter((n) => n.kind === "image").map((n) => imagePath(str(n.raw.image) ?? "", assetsValue));
  const images = useImages([logoPath, iconPath, ...imagePaths]);
  const resolveImage = useCallback((path: string) => images[imagePath(path, assetsValue)], [images, assetsValue]);

  // Zoom to fit: the window is 640 wide and 512 high, the surface leaves PAD on every side.
  useEffect(() => {
    const el = stageRef.current;
    if (!el || typeof ResizeObserver === "undefined") return;
    const apply = () => {
      const w = el.clientWidth;
      const h = el.clientHeight;
      if (w > 0) {
        const byWidth = (w - 2 * PAD) / 640;
        const byHeight = h > 0 ? (h - 2 * PAD) / 512 : byWidth;
        setFit(Math.min(1.5, Math.max(0.3, Math.floor(Math.min(byWidth, byHeight) * 100) / 100)));
      }
    };
    apply();
    const ro = new ResizeObserver(apply);
    ro.observe(el);
    return () => ro.disconnect();
  }, [stageRef]);

  // "Test UI" in the header opens the real preview of this screen.
  useEffect(() => listenForPreview(() => setPreviewOpen(true)), []);

  // The elements that have action rules get a small badge with their number.
  const badgesRef = useRef<ReturnType<typeof ruleCounts>>([]);
  badgesRef.current = ruleCounts(model, ctl.rules);

  // ---- rectangles of the hovered and the selected block, relative to the content box
  const measureChrome = useCallback(() => {
    const c = contentRef.current;
    if (!c) return;
    const cr = c.getBoundingClientRect();
    const rel = (key: string | null | undefined): R | undefined => {
      if (!key) return undefined;
      const part = builtinOf(key);
      const el = part ? c.querySelector<HTMLElement>(`[data-builtin="${part}"]`) : c.querySelector<HTMLElement>(`[data-block-path="${CSS.escape(key)}"], [data-button-path="${CSS.escape(key)}"]`);
      if (!el) return undefined;
      let r = el.getBoundingClientRect();
      // A block scrolled out of the page host is clipped to it.
      const host = el.closest<HTMLElement>("[data-replica-host]");
      const h = host?.getBoundingClientRect();
      // A host without a box (a detached tree, jsdom) clips nothing.
      if (h && h.height > 0) {
        const top = Math.max(r.top, h.top);
        const bottom = Math.min(r.bottom, h.bottom);
        if (bottom <= top) return undefined;
        r = new DOMRect(r.left, top, r.width, bottom - top);
      }
      return { l: r.left - cr.left, t: r.top - cr.top, w: r.width, h: r.height };
    };
    const badges = badgesRef.current.flatMap((b) => {
      const r = rel(b.node.key);
      return r ? [{ key: b.node.key, n: b.count, r }] : [];
    });
    const next: Rects = { sel: rel(ctl.selected), hover: hover && hover !== ctl.selected ? rel(hover) : undefined, badges, w: cr.width, h: cr.height };
    setRects((old) => (sameR(old.sel, next.sel) && sameR(old.hover, next.hover) && sameBadges(old.badges, next.badges) && old.w === next.w && old.h === next.h ? old : next));
  }, [ctl.selected, hover]);
  useLayoutEffect(measureChrome);
  useEffect(() => {
    const c = contentRef.current;
    if (!c) return;
    c.addEventListener("scroll", measureChrome, true);
    const ro = typeof ResizeObserver === "undefined" ? undefined : new ResizeObserver(measureChrome);
    ro?.observe(c);
    return () => {
      c.removeEventListener("scroll", measureChrome, true);
      ro?.disconnect();
    };
  }, [measureChrome]);

  // ---- editing text in place
  const startEdit = (el: HTMLElement) => {
    const kind = el.getAttribute("data-edit");
    if (!kind) return;
    const buttonKey = el.closest<HTMLElement>("[data-button-path]")?.getAttribute("data-button-path");
    if (buttonKey) {
      const item = model.buttons.find((b) => b.key === buttonKey);
      if (!item) return;
      const shown = (el.textContent ?? "").trim();
      const path = [...model.buttonsPath, item.index, "text"];
      const ref = wholeKey(item.text);
      if (ref) {
        const texts = s.doc.get(["texts"]);
        ctl.announce(t("designer.key.editing", { lang: t(`designer.key.lang.${lang}`), key: ref }));
        setEditing({ el, spec: { path: translationPath(texts, ref, lang), value: textIn((texts as Record<string, unknown> | undefined)?.[ref], lang) ?? "", multiline: false, optional: false, keyed: ref }, label: t("designer.edit.label", { name: ctl.buttonName(item) }) });
        return;
      }
      const previous = item.text || (item.std ? ctl.builtIn(item.std) : item.id);
      setEditing({ el, spec: { path, value: item.text || shown, multiline: false, optional: true, button: item, previous }, label: t("designer.edit.label", { name: ctl.buttonName(item) }) });
      return;
    }
    const blockKey = el.closest<HTMLElement>("[data-block-path]")?.getAttribute("data-block-path") ?? undefined;
    // The built-in title or subtitle of a standard screen is bound to its translation key: until the screen has a text of its own, the edit is the override of that key.
    const boundKey = kind === "title" ? ctl.textKeyOf("title") : kind === "description" ? ctl.textKeyOf("subtitle") : undefined;
    const bound = boundKey !== undefined && model.screen !== "custom" && (kind === "title" ? model.title === "" : !model.descriptionSet);
    let spec = resolveEdit(model, bound ? "str:" + boundKey : kind, blockKey, stripIsolates(el.textContent ?? ""), (path) => s.doc.get(path), { culture: ctl.culture, builtIn: ctl.builtInString });
    if (!spec) {
      ctl.announce(t("designer.edit.none"));
      return;
    }
    // A built-in text of the window (a summary caption, the license check box...): the edit writes a `ui.strings` override of the canvas language.
    if (spec.override) {
      ctl.announce(t("designer.bound.editing", { lang: t(`designer.key.lang.${lang}`), key: spec.override.key }));
      setEditing({ el, spec, label: t("designer.edit.label", { name: bound ? t(kind === "title" ? "blocks.screen.title" : "blocks.screen.description") : t("designer.edit.builtin") }) });
      return;
    }
    // A text that is a text key edits the translation of the language on the canvas, not the reference.
    const ref = wholeKey(str(s.doc.get(spec.path)));
    if (ref) {
      const texts = s.doc.get(["texts"]);
      spec = { ...spec, path: translationPath(texts, ref, lang), value: textIn((texts as Record<string, unknown> | undefined)?.[ref], lang) ?? "", optional: false, keyed: ref };
      ctl.announce(t("designer.key.editing", { lang: t(`designer.key.lang.${lang}`), key: ref }));
    }
    // What the text was before: the project text, or the built-in text of the default language (the default value of a new text key).
    if (!spec.keyed) spec = { ...spec, previous: str(s.doc.get(spec.path)) || (kind === "title" || kind === "description" ? ctl.builtIn(kind) : "") };
    const node = blockKey ? findNode(model, blockKey) : undefined;
    setEditing({ el, spec, label: t("designer.edit.label", { name: node ? names.blockName(node) : t(`designer.edit.${kind === "description" ? "description" : "title"}` as never) }) });
  };
  /** The text a block offers for editing: its first editable element that is not inside a block of its own. */
  const editElementOf = (key: string | null): HTMLElement | undefined => {
    const c = contentRef.current;
    if (!c) return undefined;
    if (key === null) return c.querySelector<HTMLElement>("[data-edit='title']") ?? undefined;
    const btn = c.querySelector<HTMLElement>(`[data-button-path="${CSS.escape(key)}"]`);
    if (btn) return btn;
    const block = c.querySelector<HTMLElement>(`[data-block-path="${CSS.escape(key)}"]`);
    return Array.from(block?.querySelectorAll<HTMLElement>("[data-edit]") ?? []).find((e) => e.closest("[data-block-path]") === block);
  };
  const finishEdit = (value: string | null) => {
    const e = editing;
    setEditing(null);
    if (e && value !== null) {
      const v = value.replace(/\s+$/, "");
      const previous = e.spec.previous ?? "";
      if (e.spec.button) {
        // A keyed button text edits the translation (spec.keyed); a plain one goes through saveText, which writes a translation when the canvas shows another language.
        if (v !== e.spec.value) {
          if (e.spec.keyed) ctl.setText(e.spec.path, v, false);
          else ctl.saveText({ path: e.spec.path, previous, value: v, optional: true, button: e.spec.button });
        }
      } else if (e.spec.override) {
        ctl.setOverride(e.spec.override.key, v);
      } else if (v !== e.spec.value && (v !== "" || e.spec.optional)) {
        // An emptied subtitle of a built-in screen is written as empty (no text), not removed (which would bring the built-in text back).
        if (e.spec.keyed) ctl.setText(e.spec.path, v, e.spec.optional);
        else ctl.saveText({ path: e.spec.path, previous, value: v, optional: e.spec.optional, emptyValue: e.spec.emptyValue });
      }
    }
    ctl.focusBlock(ctl.selected);
  };

  // ---- pointer and keys on the stage
  const inChrome = (e: { target: EventTarget }) => (e.target as Element).closest?.("[data-designer-chrome]") !== null;
  const onClick = (e: MouseEvent) => {
    if (inChrome(e) || editing) return;
    const el = (e.target as Element).closest<HTMLElement>("[data-block-path], [data-button-path]");
    if (!el) {
      // A built-in part of the window (logo, title, subtitle, hint, manufacturer, status icon): selectable, with its own properties, but not an element of the layout.
      const part = (e.target as Element).closest<HTMLElement>("[data-builtin]")?.getAttribute("data-builtin");
      const own = part === "title" || part === "subtitle" ? model.screen === "custom" : false;
      if (part && !own) {
        ctl.announce(t(`designer.fixed.${part}` as never));
        ctl.select("builtin:" + part, true);
        return;
      }
    }
    ctl.select(el ? (el.getAttribute("data-block-path") ?? el.getAttribute("data-button-path")) : null, true);
  };
  const onDoubleClick = (e: MouseEvent) => {
    if (inChrome(e) || editing) return;
    const el = (e.target as Element).closest<HTMLElement>("[data-edit]");
    if (el) startEdit(el);
  };
  const onPointerMove = (e: PointerEvent) => {
    if (dragging || inChrome(e)) return;
    const hit = (e.target as Element).closest?.("[data-block-path], [data-button-path], [data-builtin]");
    const part = hit?.getAttribute("data-builtin");
    const key = hit?.getAttribute("data-block-path") ?? hit?.getAttribute("data-button-path") ?? (part && !(model.screen === "custom" && (part === "title" || part === "subtitle")) ? "builtin:" + part : null);
    setHover((old) => (old === key ? old : key));
  };
  const onStageKey = (e: KeyboardEvent<HTMLDivElement>) => {
    if (e.target !== e.currentTarget || editing) return;
    if (e.key === "Enter" || e.key === "F2") {
      const el = editElementOf(null);
      if (el) {
        e.preventDefault();
        startEdit(el);
      }
    } else if ((e.key === "ArrowDown" || e.key === "ArrowRight") && model.nodes[0]) {
      e.preventDefault();
      ctl.select(model.nodes[0].key, true);
    }
  };

  // ---- the block that wraps each element of the replica
  const renderBlock = useCallback((info: BlockRenderInfo) => <BlockShell info={info} rtl={rtl} onEdit={(key) => {
    const el = editElementOf(key);
    if (el) startEdit(el);
    else ctl.announce(t("designer.edit.none"));
  }} />, [rtl, ctl, model]); // eslint-disable-line react-hooks/exhaustive-deps

  const renderButton = useCallback((info: ButtonRenderInfo) => <ButtonShell info={info} rtl={rtl} onEdit={(key) => {
    const el = editElementOf(key);
    if (el) startEdit(el);
  }} />, [rtl, ctl, model]); // eslint-disable-line react-hooks/exhaustive-deps

  // ---- drawing helpers
  const box = (r: R): CSSProperties => ({ left: r.l, top: r.t, width: r.w, height: r.h });
  const content = contentRef.current;
  const cr = content?.getBoundingClientRect();
  const target = drag.drag?.target ?? null;
  const selNode = ctl.selected ? findNode(model, ctl.selected) : undefined;
  const hoverNode = hover ? findNode(model, hover) : undefined;
  const hoverButton = hover ? model.buttons.find((b) => b.key === hover) : undefined;
  const selButton = ctl.selected ? model.buttons.find((b) => b.key === ctl.selected) : undefined;
  const hoverPart = builtinOf(hover);
  const selPart = ctl.selectedBuiltin;
  const bounds = { w: rects.w, h: rects.h };
  const launch = readLaunch(s.doc.get(LAUNCH_PATH));
  // The text key the selected element's text refers to, for the badge.
  const selKey = (() => {
    if (!ctl.selected) return undefined;
    const el = contentRef.current ? editElementOf(ctl.selected) : undefined;
    const kind = el?.getAttribute("data-edit");
    if (!el || !kind || el.hasAttribute("data-button-path")) return undefined;
    const spec = resolveEdit(model, kind, ctl.selected, "", (path) => s.doc.get(path));
    return spec ? wholeKey(str(s.doc.get(spec.path))) : undefined;
  })();
  // What "Try it" starts with: the flow, the language and the theme the canvas shows now.
  const trial = { mode: ctl.flowView, language: ctl.culture, theme: dark ? ("dark" as const) : ("light" as const) };
  const invalidText = target?.invalid ? t(`designer.why.${target.invalid}` as never) : undefined;

  return (
    <div className={styles.root}>
      <div className={styles.top}>
        <div className={styles.group} role="group" aria-label={t("designer.zoom")}>
          <ToggleButton size="small" className={styles.toggle} appearance="subtle" icon={<ZoomFit16Regular />} checked={zoomMode === "fit"} onClick={() => setZoomMode("fit")}>
            {t("designer.zoom.fit")}
          </ToggleButton>
          <ToggleButton size="small" className={styles.toggle} appearance="subtle" checked={zoomMode === 1} onClick={() => setZoomMode(1)}>
            100%
          </ToggleButton>
          <ToggleButton size="small" className={styles.toggle} appearance="subtle" checked={zoomMode === 1.5} onClick={() => setZoomMode(1.5)}>
            150%
          </ToggleButton>
        </div>
        <div className={styles.bottom} role="toolbar" aria-label={t("designer.tools")}>
          <IconButton label={t("designer.undo")} icon={<ArrowUndo16Regular />} disabled={!ctl.history.canUndo} onClick={() => ctl.history.undo()} />
          <IconButton label={t("designer.redo")} icon={<ArrowRedo16Regular />} disabled={!ctl.history.canRedo} onClick={() => ctl.history.redo()} />
          {ctl.target.kind === "standard" && (
            <Tooltip content={ctl.model.customized ? t("designer.reset.tip") : t("designer.reset.tipDefault")} relationship="description">
              <Button size="small" appearance="subtle" icon={<ArrowCounterclockwise16Regular />} aria-label={t("designer.reset")} disabledFocusable={!ctl.model.customized} onClick={() => ctl.reset()} />
            </Tooltip>
          )}
        </div>
        {!inFlow(flowOf(s.doc.get(model.base)), ctl.flowView) && (
          <span className={styles.flowNote} role="status" data-flow-note="">
            {t(ctl.flowView === "upgrade" ? "designer.flowview.note.notUpgrade" : "designer.flowview.note.notInstall")}
          </span>
        )}
        <span className={styles.grow} />
        <Tooltip content={t("designer.preview.tip")} relationship="description">
          <Button size="small" appearance="subtle" icon={<Open16Regular />} aria-label={t("designer.preview")} onClick={() => setPreviewOpen(true)} />
        </Tooltip>
        <TryIt initial={trial} />
        <div className={styles.group}>
          <div className={styles.group} role="group" aria-label={t("designer.theme")}>
            <Tooltip content={t("designer.theme.light")} relationship="label">
              <ToggleButton size="small" appearance="subtle" icon={<WeatherSunny16Regular />} checked={!dark} onClick={() => setDark(false)} aria-label={t("designer.theme.light")} />
            </Tooltip>
            <Tooltip content={t("designer.theme.dark")} relationship="label">
              <ToggleButton size="small" appearance="subtle" icon={<WeatherMoon16Regular />} checked={dark} onClick={() => setDark(true)} aria-label={t("designer.theme.dark")} />
            </Tooltip>
          </div>
          <div className={styles.group} role="group" aria-label={t("designer.language")}>
            <ToggleButton size="small" className={styles.toggle} appearance="subtle" checked={lang === "en"} onClick={() => setLang("en")} lang="en">
              English
            </ToggleButton>
            <ToggleButton size="small" className={styles.toggle} appearance="subtle" checked={lang === "he"} onClick={() => setLang("he")} lang="he">
              עברית
            </ToggleButton>
          </div>
        </div>
      </div>

      <div
        ref={stageRef}
        className={styles.scroller}
        tabIndex={-1}
        role="group"
        aria-label={t("designer.canvas", { name: screenName })}
        data-designer-stage=""
        onClick={onClick}
        onDoubleClick={onDoubleClick}
        onPointerMove={onPointerMove}
        onPointerLeave={() => setHover(null)}
        onKeyDown={onStageKey}
      >
        <div className={styles.content} ref={contentRef}>
          <div className={styles.replica}>
            <InstallerReplica
              screen={model}
              product={{ name: p.name || t("designer.sampleProduct"), version: sampleVersion(p.version), manufacturer: p.manufacturer || undefined, logoUrl: images[logoPath.trim()], iconUrl: images[iconPath.trim()] }}
              strings={ctl.overrides}
              resolveImage={resolveImage}
              lang={lang}
              dark={dark}
              accent={accent}
              zoom={zoom}
              oldVersion={ctl.flowView === "upgrade" ? previousVersion(sampleVersion(p.version)) : undefined}
              launchApp={launch.path !== ""}
              launchChecked={launch.checked}
              launchText={launch.text !== "" ? launch.text : undefined}
              ghostParts
              renderBlock={renderBlock}
              resolveText={resolveText}
              renderButton={renderButton}
              showHiddenButtons
            />
          </div>
          <div className={styles.overlay} data-designer-overlay="">
            {!dragging &&
              rects.badges.map((b) => (
                <span
                  key={b.key}
                  className={styles.actionsBadge}
                  style={{ top: b.r.t - 8, ...(rtl ? { left: b.r.l - 6 } : { left: b.r.l + b.r.w - 22 }) }}
                  role="img"
                  aria-label={t("designer.actions.badge", { n: b.n })}
                  data-actions-badge={b.key}
                >
                  <Flash12Filled />
                  {b.n}
                </span>
              ))}
            {rects.hover && !dragging && !editing && (
              <div className={styles.hover} style={box(rects.hover)}>
                {hoverNode && <span className={styles.hoverChip} dir="auto">{isolateRuns(names.blockName(hoverNode))}</span>}
                {hoverButton && <span className={styles.hoverChip}>{ctl.buttonName(hoverButton)}</span>}
                {hoverPart && <span className={styles.hoverChip}>{t(`designer.builtin.${hoverPart}` as never)}</span>}
              </div>
            )}
            {rects.sel && (selNode || selButton || selPart) && !editing && (
              <>
                <div className={styles.selected} style={box(rects.sel)} data-designer-selection="" />
                {!dragging && selNode && <SelectionBar node={selNode} sel={rects.sel} bounds={bounds} rtl={rtl} />}
                {selKey && <span className={styles.keyBadge} style={{ top: rects.sel.t + rects.sel.h + 2, ...(rtl ? { right: Math.min(Math.max(0, rects.w - (rects.sel.l + rects.sel.w)), Math.max(0, rects.w - 120)) } : { left: Math.min(Math.max(0, rects.sel.l), Math.max(0, rects.w - 120)) }) }} data-key-badge="">{t("designer.key.badge", { key: selKey })}</span>}
                {selButton && !dragging && <ButtonBar item={selButton} sel={rects.sel} bounds={bounds} rtl={rtl} />}
              </>
            )}
            {target && cr && target.line && !target.invalid && !target.noop && (
              <div className={styles.line} style={{ left: target.line.x1 - cr.left, width: target.line.x2 - target.line.x1, top: target.line.y - cr.top - 1 }} data-drop-line="">
                <span className={styles.dot} style={{ left: -3 }} />
                <span className={styles.dot} style={{ right: -3 }} />
              </div>
            )}
            {target && cr && target.zone && !target.noop && (
              <div
                className={mergeClasses(styles.zone, target.invalid && styles.zoneInvalid)}
                style={{ left: target.zone.left - cr.left, top: target.zone.top - cr.top, width: target.zone.right - target.zone.left, height: Math.max(40, target.zone.bottom - target.zone.top) }}
                data-drop-zone=""
              >
                {target.invalid ? invalidText : t("blocks.dropHere")}
              </div>
            )}
            {target && cr && target.invalid && target.line && (
              <div className={mergeClasses(styles.zone, styles.zoneInvalid)} style={{ left: target.line.x1 - cr.left, top: target.line.y - cr.top - 10, width: target.line.x2 - target.line.x1, height: 20 }} data-drop-invalid="" />
            )}
            {editing && content && (
              <InlineEditor
                element={editing.el}
                container={content}
                spec={editing.spec}
                zoom={zoom}
                rtl={rtl}
                label={editing.label}
                onCommit={(v) => finishEdit(v)}
                onCancel={() => finishEdit(null)}
              />
            )}
          </div>
        </div>
      </div>

      <p className={styles.hint} title={t("designer.canvas.hint")}>{t("designer.canvas.hint")}</p>
      <RealPreview target={ctl.target} name={screenName} open={previewOpen} onOpenChange={setPreviewOpen} trial={trial} />
    </div>
  );
}

/** A version older than the one drawn, for the preview of an upgrade (the "old version" the setup found). */
export function previousVersion(v: string): string {
  const [major = 1, minor = 0, patch = 0] = v.split(".").map((x) => Number(x));
  if (patch > 0) return `${major}.${minor}.${patch - 1}`;
  if (minor > 0) return `${major}.${minor - 1}.0`;
  return major > 0 ? `${major - 1}.9.0` : "0.0.0";
}

/** The version to draw: the project's own when it is a number, a neutral sample otherwise (`from-assembly` is only known after the build). */
export function sampleVersion(v: string): string {
  return /^\d+(\.\d+){1,3}$/.test(v.trim()) ? v.trim() : "1.0.0";
}

function target_name(ctl: ReturnType<typeof useController>, t: ReturnType<typeof useT>): string {
  return ctl.target.kind === "page" ? ctl.target.page.title || ctl.target.page.id || t("experience.newPageTitle") : t(`experience.page.${ctl.target.name}`);
}

/** Makes the replica's element of one block selectable, draggable and reachable by keyboard. */
function BlockShell({ info, rtl, onEdit }: { info: BlockRenderInfo; rtl: boolean; onEdit: (key: string) => void }) {
  const ctl = useController();
  const dragCtx = useDrag();
  const names = useNames();
  const t = useT();
  const { node } = info;
  const { attributes, listeners, setNodeRef, isDragging } = useDraggable({ id: BLOCK_ID + node.key, data: { type: "move", key: node.key } });
  const registry = dragCtx.listeners;
  registry.current.set(node.key, (listeners ?? {}) as never);
  useEffect(() => () => void registry.current.delete(node.key), [registry, node.key]);

  const first = ctl.model.nodes[0]?.key;
  const current = ctl.selected !== null && findNode(ctl.model, ctl.selected) ? ctl.selected : first;
  const selected = ctl.selected === node.key;
  const name = names.blockName(node) + (info.locked ? `, ${t("designer.locked")}` : "");

  const select = (n: BlockNode | undefined) => n && ctl.select(n.key, true);
  const siblings = () => locate(ctl.model, node);
  const onKeyDown = (e: KeyboardEvent<HTMLElement>) => {
    (listeners?.onKeyDown as ((e: KeyboardEvent) => void) | undefined)?.(e);
    if (e.defaultPrevented || e.target !== e.currentTarget || dragCtx.drag) return;
    const mod = e.ctrlKey || e.metaKey;
    const eat = () => {
      e.preventDefault();
      e.stopPropagation();
    };
    if (e.altKey && (e.key === "ArrowUp" || e.key === "ArrowDown")) {
      eat();
      ctl.step(node, e.key === "ArrowUp" ? -1 : 1);
    } else if (e.altKey && (e.key === "ArrowLeft" || e.key === "ArrowRight")) {
      eat();
      ctl.sideways(node, e.key === "ArrowLeft" ? -1 : 1, rtl);
    } else if (e.key === "Delete" || (e.key === "Backspace" && !mod)) {
      eat();
      ctl.remove(node);
    } else if (mod && e.key.toLowerCase() === "d") {
      eat();
      ctl.duplicate(node);
    } else if (!mod && (e.key === "Enter" || e.key === "F2")) {
      eat();
      onEdit(node.key);
    } else if (e.key === "Escape") {
      eat();
      ctl.select(null, true);
    } else if (!e.altKey && !mod && (e.key === "ArrowUp" || e.key === "ArrowDown")) {
      const at = siblings();
      const next = at?.container.nodes[at.index + (e.key === "ArrowUp" ? -1 : 1)];
      eat();
      select(next);
    } else if (!e.altKey && !mod && (e.key === "ArrowRight" || e.key === "ArrowLeft")) {
      eat();
      // "Into" is the key that points away from the start of the line.
      const into = (e.key === "ArrowRight") !== rtl;
      if (into) select(node.kind === "group" ? node.children[0] : node.kind === "columns" ? node.columns.find((c) => c.length > 0)?.[0] : undefined);
      else select(siblings()?.container.owner);
    }
  };

  // A block whose condition is false in the flow that is previewed (for example "only in an upgrade" while a new install is shown) is drawn faint, still selectable.
  const off = hiddenIn(node.when, ctl.flowView);
  const el = info.element as ReactElement<{ style?: CSSProperties }>;
  return cloneElement(el as ReactElement<Record<string, unknown>>, {
    style: off ? { ...(el.props.style ?? {}), opacity: 0.35 } : el.props.style,
    "data-flow-off": off ? "true" : undefined,
    ref: setNodeRef,
    role: "group",
    tabIndex: node.key === current ? 0 : -1,
    "aria-label": name,
    "aria-current": selected ? "true" : undefined,
    "aria-describedby": attributes["aria-describedby"],
    "data-dragging": isDragging ? "true" : undefined,
    onPointerDown: listeners?.onPointerDown,
    onKeyDown,
    onFocus: (e: React.FocusEvent<HTMLElement>) => {
      if (e.target === e.currentTarget && !selected) ctl.select(node.key);
    },
  });
}
