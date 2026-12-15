import { createContext, useContext, type CSSProperties, type ReactNode } from "react";
import { isRequiredPart, type BlockNode } from "../../screens/experience/blocks";
import { useStyles } from "./styles";
import { expandText, replicaStrings, type ReplicaLang, type ReplicaStrings } from "./strings";
import type { BlockRenderInfo, InstallerReplicaProps, ReplicaScreen } from "./types";

/** Everything the parts need, built once per render of the replica. */
export interface Env {
  screen: ReplicaScreen;
  props: InstallerReplicaProps;
  lang: ReplicaLang;
  /** Native strings with the placeholders of the current product already substituted. */
  S: ReplicaStrings;
  /** Expands %PRODUCT%, %VERSION%, [ProductName] and [ProductVersion] in a text. */
  ex: (text: string) => string;
  oldVersion: string;
  installDir: string;
}

const EnvContext = createContext<Env | undefined>(undefined);
export const EnvProvider = EnvContext.Provider;

export function useEnv(): Env {
  const e = useContext(EnvContext);
  if (!e) throw new Error("replica component used outside InstallerReplica");
  return e;
}

export function makeEnv(props: InstallerReplicaProps): Env {
  const lang = props.lang ?? "en";
  const oldVersion = props.oldVersion ?? "1.0.0";
  const vars = { product: props.product.name, version: props.product.version, old: oldVersion, code: props.errorCode ?? 1603 };
  return {
    screen: props.screen,
    props,
    lang,
    S: replicaStrings(lang, vars),
    ex: (t) => expandText(props.resolveText ? props.resolveText(t) : t, vars),
    oldVersion,
    installDir: props.installDir ?? `C:\\Program Files\\${props.product.manufacturer || props.product.name}\\${props.product.name}`,
  };
}

/** Position of a classic-screen element in DIPs of the 640x480 client area. `x` follows the reading direction (it is the inline start). */
export function abs(x: number, y: number, w?: number, h?: number): CSSProperties {
  return { position: "absolute", insetInlineStart: x, top: y, width: w, height: h };
}

export interface WrapProps {
  node: BlockNode;
  containerKey: string;
  depth: number;
  style?: CSSProperties;
  className?: string;
  children: ReactNode;
}

/** The addressable element of a block or part. The designer's `renderBlock` hook wraps it. */
export function Wrap({ node, containerKey, depth, style, className, children }: WrapProps) {
  const env = useEnv();
  const s = useStyles();
  const locked = isRequiredPart({ screen: env.screen.screen } as never, node);
  const base = env.screen.blocksPath.join(".");
  const element = (
    <div
      className={className ? `${s.block} ${className}` : s.block}
      style={style}
      data-block-path={node.key}
      data-block-rel={node.key.startsWith(base + ".") ? node.key.slice(base.length + 1) : node.key}
      data-block-kind={node.kind}
      data-block-part={node.part}
      data-locked={locked ? "true" : undefined}
    >
      {children}
    </div>
  );
  const hook = env.props.renderBlock;
  const info: BlockRenderInfo = { node, element, locked, containerKey, depth };
  return <>{hook ? hook(info) : element}</>;
}
