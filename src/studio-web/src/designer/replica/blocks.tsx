// The blocks of docs/ui-blocks.md drawn with the layout rules of the native UI (gap 8, group padding 12, field rows and so on).
import { mergeClasses } from "@fluentui/react-components";
import { Fragment } from "react";
import { str } from "../../doc/model";
import { appearanceOf, type Appearance } from "../../screens/experience/appearance";
import { isHeroPart, type BlockNode } from "../../screens/experience/blocks";
import type { PageFieldModel } from "../../screens/experience/flow";
import { boxCss, cssColor, layoutCss, textCss } from "./appearance";
import { Button, CheckRow, Chevron, Ltr } from "./bits";
import { Wrap, useEnv } from "./env";
import { PartBody, partIsEmpty } from "./parts";
import { useStyles } from "./styles";

const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);

const SPACER: Record<string, number> = { small: 8, medium: 16, large: 32 };

/** The space each welcome hero part carries under it on top of the 8 between blocks (native PartHeight: logo 72 + 20, title + 4, subtitle + 4, hint + 8). */
const HERO_SPACE: Record<string, number> = { logo: 20, title: 4, subtitle: 4, hint: 8 };

/** Children of one list, in order. The caller owns the container element (it carries `data-drop-container`). */
export function BlockList({ nodes, containerKey, depth }: { nodes: BlockNode[]; containerKey: string; depth: number }) {
  return (
    <>
      {nodes.map((n) => (
        <Fragment key={n.key}>
          <BlockView node={n} containerKey={containerKey} depth={depth} />
        </Fragment>
      ))}
    </>
  );
}

/** True when the native UI reserves a message line (2 + 16) under the field: a hint, required, pattern, min or max, or one of the validated types. */
export function fieldHasMessageLine(f: PageFieldModel, raw: Record<string, unknown> | undefined): boolean {
  if (["number", "port", "path", "url", "email"].includes(f.type)) return true;
  return f.hint !== "" || f.required || str(raw?.pattern) !== "" || raw?.min !== undefined || raw?.max !== undefined;
}

function FieldView({ f, raw, ap }: { f: PageFieldModel; raw: Record<string, unknown> | undefined; ap: Appearance }) {
  const { ex, S } = useEnv();
  const s = useStyles();
  const label = ex(f.label || f.id) + (f.required ? " *" : "");
  const sample = f.defaultValue !== undefined ? String(f.defaultValue) : "";
  const labelStyle = textCss(ap);
  const radios = f.type === "choice" && f.options.length > 0 && f.options.length <= 4;
  let control;
  if (f.type === "checkbox") {
    control = <CheckRow label={label} on={f.defaultValue === true} dataEdit="label" labelStyle={labelStyle} />;
  } else if (radios) {
    const selected = Math.max(0, f.options.indexOf(sample));
    control = f.options.map((o, i) => (
      <div key={i} className={s.checkRow}>
        <span className={mergeClasses(s.radio, i === selected && s.radioOn)} aria-hidden="true" />
        <span>{o}</span>
      </div>
    ));
  } else if (f.type === "choice") {
    control = (
      <div className={s.frame}>
        <span dir="auto">{f.options.includes(sample) ? sample : (f.options[0] ?? "")}</span>
        <Chevron />
      </div>
    );
  } else if (f.type === "path") {
    control = (
      <div className={s.ctlRow}>
        <div className={s.frame}>
          <Ltr>{sample}</Ltr>
        </div>
        <Button text={S.browse.replace("&", "")} style={{ position: "relative", width: 88, flexShrink: 0 }} kind="browse" />
      </div>
    );
  } else if (f.type === "password") {
    control = (
      <div className={s.ctlRow}>
        <div className={s.frame}>
          <Ltr>{"\u2022".repeat(sample ? Math.min(sample.length, 12) : 8)}</Ltr>
        </div>
        <Button text={S.show} style={{ position: "relative", width: 64, flexShrink: 0 }} kind="show" />
      </div>
    );
  } else if (f.type === "multiline") {
    // `rows` 2..8 (default 3): a 20 px line each plus the padding of the box.
    const rows = typeof raw?.rows === "number" ? Math.min(8, Math.max(2, Math.round(raw.rows))) : 3;
    control = (
      <div className={mergeClasses(s.frame, s.multiline)} style={{ height: rows * 20 + 14 }} data-multiline-rows={rows}>
        <span dir="auto">{sample}</span>
      </div>
    );
  } else {
    control = (
      <div className={s.frame}>
        <span dir="auto">{sample}</span>
      </div>
    );
  }
  return (
    <div>
      {f.type !== "checkbox" && (
        <div className={s.label} data-edit="label" style={labelStyle}>
          {label}
        </div>
      )}
      {control}
      {fieldHasMessageLine(f, raw) && (
        <div className={s.hint} data-edit="hint" data-message-line="">
          {f.hint ? ex(f.hint) : ""}
        </div>
      )}
    </div>
  );
}

const KIND_VAR: Record<string, string> = { info: "--ir-accent", success: "--ir-success", warning: "--ir-warning", error: "--ir-error" };

/** The icon of a callout: a circle (a triangle for a warning) with the mark of its kind, drawn in the color of the kind. */
function CalloutIcon({ kind }: { kind: string }) {
  const s = useStyles();
  const stroke = { fill: "none", strokeWidth: 1.4, strokeLinecap: "round" as const, strokeLinejoin: "round" as const };
  // The stroke is set directly (not through `color`) so that a text color written on the callout does not repaint its icon.
  return (
    <svg className={s.calloutIcon} viewBox="0 0 16 16" aria-hidden="true" data-callout-icon={kind}>
      <g style={{ stroke: `var(${KIND_VAR[kind] ?? KIND_VAR.info})` }}>
      {kind === "warning" ? (
        <>
          <path d="M8 2 14.5 13.5h-13z" {...stroke} />
          <path d="M8 6.5v3.2M8 11.6v.1" {...stroke} />
        </>
      ) : (
        <>
          <circle cx="8" cy="8" r="6.2" {...stroke} />
          {kind === "success" ? <path d="m5.2 8.2 2 2 3.6-4" {...stroke} /> : kind === "error" ? <path d="m5.8 5.8 4.4 4.4m0-4.4-4.4 4.4" {...stroke} /> : <path d="M8 7.2v4M8 4.9v.1" {...stroke} />}
        </>
      )}
      </g>
    </svg>
  );
}

function ListView({ items, marker }: { items: string[]; marker: string }) {
  const { ex } = useEnv();
  const s = useStyles();
  return (
    <ul className={s.listRoot} data-list-marker={marker}>
      {items.map((item, i) => (
        <li key={i} className={s.listItem}>
          <span className={s.listMarker} aria-hidden="true" data-marker="">
            {marker === "number" ? <Ltr>{`${i + 1}.`}</Ltr> : marker === "check" ? "\u2713" : "\u2022"}
          </span>
          <span dir="auto">{ex(item)}</span>
        </li>
      ))}
    </ul>
  );
}

function ImageView({ node, ap }: { node: BlockNode; ap: Appearance }) {
  const { props, S } = useEnv();
  const s = useStyles();
  const o = node.raw;
  const h = typeof o.height === "number" ? Math.min(400, Math.max(16, o.height)) : 120;
  const side = ap.align ?? o.align;
  const justify = side === "center" ? "center" : side === "end" ? "flex-end" : "flex-start";
  const box = boxCss(ap);
  const src = props.resolveImage?.(str(o.image));
  return (
    <div className={s.imageRow} style={{ justifyContent: justify }}>
      {src ? (
        <img className={s.img} src={src} alt="" style={{ ...(typeof o.height === "number" ? { height: h } : { maxHeight: 120 }), ...box }} />
      ) : (
        <div className={s.imageBox} style={{ height: h, ...box }} role="img" aria-label={str(o.image) || S.chooseImage} data-image-empty={str(o.image) === "" ? "true" : undefined}>
          {str(o.image) === "" ? S.chooseImage : <Ltr>{str(o.image)}</Ltr>}
        </div>
      )}
    </div>
  );
}

/** One block or part with its addressable wrapper. */
export function BlockView({ node, containerKey, depth }: { node: BlockNode; containerKey: string; depth: number }) {
  const env = useEnv();
  const { ex } = env;
  const s = useStyles();
  const o = node.raw;
  const ap = appearanceOf(node);
  // Layout keys go on the element of the block in the column; the text keys (and, for plain text blocks, the box) too, so what is inside inherits them.
  const textOnWrap = node.kind === "text" || node.kind === "link" || node.kind === "list" || node.kind === "callout" || node.kind === "part";
  const boxOnWrap = node.kind === "text" || node.kind === "link" || node.kind === "list";
  const wrapStyle = (extra?: React.CSSProperties): React.CSSProperties => {
    const own = { ...layoutCss(ap), ...(textOnWrap ? textCss(ap) : {}), ...(boxOnWrap ? boxCss(ap) : {}) };
    const merged = { ...own, ...extra };
    // The space after adds to the space a block already carries under it (the welcome hero lines).
    if (extra?.marginBottom !== undefined && ap.spaceAfter !== undefined) merged.marginBottom = Number(extra.marginBottom) + ap.spaceAfter;
    return merged;
  };
  const apClasses = textOnWrap ? mergeClasses(ap.size !== undefined && s.apSize, ap.weight !== undefined && s.apWeight, ap.color !== undefined && s.apColor) : "";
  const wrap = (body: React.ReactNode, extra?: { style?: React.CSSProperties; className?: string }) => (
    <Wrap node={node} containerKey={containerKey} depth={depth} style={wrapStyle(extra?.style)} className={mergeClasses(extra?.className, apClasses) || undefined}>
      {body}
    </Wrap>
  );
  switch (node.kind) {
    case "text": {
      const style = str(o.style);
      const cls = style === "heading" ? s.textHeading : style === "note" ? s.textNote : s.textBody;
      return wrap(
        <div className={cls}>
          <span data-edit="text">{ex(str(o.text))}</span>
        </div>,
      );
    }
    case "field":
      return wrap(node.field ? <FieldView f={node.field} raw={isObj(o.field) ? o.field : undefined} ap={ap} /> : null);
    case "image":
      return wrap(<ImageView node={node} ap={ap} />);
    case "link":
      return wrap(
        <span className={s.link}>
          <span data-edit="text">{ex(str(o.link))}</span>
        </span>,
      );
    case "action": {
      const a = isObj(o.action) ? o.action : {};
      return wrap(
        <div className={mergeClasses(s.button, s.actionBtn)} role="button" data-replica-button="action">
          <span data-edit="text">{ex(str(a.label))}</span>
        </div>,
      );
    }
    case "group": {
      const key = `${node.key}.blocks`;
      return wrap(
        <div className={s.group} style={boxCss(ap)}>
          <div className={s.groupHead} data-edit="text" style={textCss(ap)}>
            {ex(str(o.group))}
          </div>
          <div className={s.list} data-drop-container={key}>
            <BlockList nodes={node.children} containerKey={key} depth={depth + 1} />
          </div>
        </div>,
      );
    }
    case "columns": {
      const n = Math.min(3, Math.max(1, node.columns.length));
      return wrap(
        <div className={s.columns} style={{ gridTemplateColumns: `repeat(${n}, minmax(0, 1fr))` }}>
          {node.columns.map((c, i) => {
            const key = `${node.key}.columns.${i}`;
            return (
              <div key={key} className={s.list} data-drop-container={key}>
                <BlockList nodes={c} containerKey={key} depth={depth + 1} />
              </div>
            );
          })}
        </div>,
      );
    }
    case "spacer":
      return wrap(null, { style: { height: SPACER[str(o.spacer)] ?? 16 } });
    case "button": {
      const style = str(o.button) === "" ? "" : str(o.style);
      const filled = ap.width !== undefined;
      const box = boxCss(ap);
      return wrap(
        <div
          className={mergeClasses(s.button, s.blockBtn, style === "primary" && s.primary, style === "link" && s.linkButton)}
          role="button"
          data-replica-button="block"
          data-button-style={style || "default"}
          style={{ ...(filled ? { display: "flex", width: "100%" } : {}), ...textCss(ap), ...box }}
        >
          <span data-edit="text">{ex(str(o.button))}</span>
        </div>,
      );
    }
    case "divider":
      return wrap(<div className={s.divider} data-divider="" style={ap.color !== undefined ? { backgroundColor: cssColor(ap.color) } : undefined} />);
    case "callout": {
      const kind = str(o.kind) in KIND_VAR ? str(o.kind) : "info";
      const v = `var(${KIND_VAR[kind]})`;
      const title = str(o.title);
      return wrap(
        <div className={s.callout} data-callout-kind={kind} style={{ backgroundColor: `color-mix(in srgb, ${v} 14%, transparent)`, borderColor: `color-mix(in srgb, ${v} 40%, transparent)`, ...boxCss(ap) }}>
          <CalloutIcon kind={kind} />
          <div className={s.calloutBody}>
            {title !== "" && (
              <span className={s.calloutTitle} data-edit="calloutTitle">
                {ex(title)}
              </span>
            )}
            <span data-edit="text">{ex(str(o.callout))}</span>
          </div>
        </div>,
      );
    }
    case "list": {
      const items = (Array.isArray(o.list) ? o.list : []).map((x) => (typeof x === "string" ? x : str(x)));
      const marker = ["number", "check"].includes(str(o.marker)) ? str(o.marker) : "bullet";
      return wrap(<ListView items={items} marker={marker} />);
    }
    case "part":
      // The copy button of the fail screen lives in the footer (the footer draws and wraps it).
    {
      if (node.part === "logLink") return null;
      if (!partIsEmpty(node.part, env)) return wrap(<PartBody part={node.part} />, isHeroPart(node.part) ? { style: { marginBottom: HERO_SPACE[node.part!] } } : undefined);
      const ghost = node.part === "launchApp" ? env.S.launchGhost : node.part === "resultMessage" ? env.S.restartGhost : node.part === "subtitle" && env.screen.screen === "welcome" ? env.S.subtitleGhost : undefined;
      if (env.props.ghostParts !== true || ghost === undefined) return null;
      return wrap(<div className={s.ghostPart} data-part-ghost="">{ghost}</div>);
    }
  }
}
