// The blocks of docs/ui-blocks.md drawn with the layout rules of the native UI (gap 8, group padding 12, field rows and so on).
import { mergeClasses } from "@fluentui/react-components";
import { Fragment } from "react";
import { str } from "../../doc/model";
import { isHeroPart, type BlockNode } from "../../screens/experience/blocks";
import type { PageFieldModel } from "../../screens/experience/flow";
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

function FieldView({ f, raw }: { f: PageFieldModel; raw: Record<string, unknown> | undefined }) {
  const { ex, S } = useEnv();
  const s = useStyles();
  const label = ex(f.label || f.id) + (f.required ? " *" : "");
  const sample = f.defaultValue !== undefined ? String(f.defaultValue) : "";
  const radios = f.type === "choice" && f.options.length > 0 && f.options.length <= 4;
  let control;
  if (f.type === "checkbox") {
    control = <CheckRow label={label} on={f.defaultValue === true} dataEdit="label" />;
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
        <div className={s.label} data-edit="label">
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

function ImageView({ node }: { node: BlockNode }) {
  const { props, S } = useEnv();
  const s = useStyles();
  const o = node.raw;
  const h = typeof o.height === "number" ? Math.min(400, Math.max(16, o.height)) : 120;
  const justify = o.align === "center" ? "center" : o.align === "end" ? "flex-end" : "flex-start";
  const src = props.resolveImage?.(str(o.image));
  return (
    <div className={s.imageRow} style={{ justifyContent: justify }}>
      {src ? (
        <img className={s.img} src={src} alt="" style={typeof o.height === "number" ? { height: h } : { maxHeight: 120 }} />
      ) : (
        <div className={s.imageBox} style={{ height: h }} role="img" aria-label={str(o.image) || S.chooseImage} data-image-empty={str(o.image) === "" ? "true" : undefined}>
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
  const wrap = (body: React.ReactNode, extra?: { style?: React.CSSProperties; className?: string }) => (
    <Wrap node={node} containerKey={containerKey} depth={depth} {...extra}>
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
      return wrap(node.field ? <FieldView f={node.field} raw={isObj(o.field) ? o.field : undefined} /> : null);
    case "image":
      return wrap(<ImageView node={node} />);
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
        <div className={s.group}>
          <div className={s.groupHead} data-edit="text">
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
