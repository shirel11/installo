import {
  ArrowBidirectionalUpDown16Regular,
  Box16Regular,
  Button16Regular,
  CheckboxChecked16Regular,
  CursorHover16Regular,
  FolderOpen16Regular,
  Image16Regular,
  Info16Regular,
  LayoutColumnThree16Regular,
  LayoutColumnTwo16Regular,
  LineHorizontal116Regular,
  Note16Regular,
  Link16Regular,
  Password16Regular,
  PuzzlePiece16Regular,
  TextBulletList16Regular,
  TextBulletListLtr16Regular,
  TextAlignLeft16Regular,
  TextDescription16Regular,
  TextField16Regular,
  TextFont16Regular,
  TextT16Regular,
} from "@fluentui/react-icons";
import type { ReactElement } from "react";
import { useT } from "../state/context";
import type { BlockKind, BlockNode, PaletteItem } from "../screens/experience/blocks";

/** Icon of a block of the screen. */
export function iconOfNode(n: BlockNode): ReactElement {
  switch (n.kind) {
    case "text":
      return n.raw.style === "heading" ? <TextFont16Regular /> : <TextT16Regular />;
    case "field":
      return iconOfField(n.field?.type);
    case "image":
      return <Image16Regular />;
    case "link":
      return <Link16Regular />;
    case "action":
      return <Button16Regular />;
    case "group":
      return <Box16Regular />;
    case "columns":
      return n.columns.length >= 3 ? <LayoutColumnThree16Regular /> : <LayoutColumnTwo16Regular />;
    case "spacer":
      return <ArrowBidirectionalUpDown16Regular />;
    case "button":
      return <CursorHover16Regular />;
    case "divider":
      return <LineHorizontal116Regular />;
    case "callout":
      return <Note16Regular />;
    case "list":
      return <TextBulletListLtr16Regular />;
    case "part":
      // The four lines of the welcome hero have the icons of the built-in parts they were before they became blocks.
      return n.part === "logo" ? <Image16Regular /> : n.part === "title" ? <TextFont16Regular /> : n.part === "subtitle" ? <TextDescription16Regular /> : n.part === "hint" ? <Info16Regular /> : <PuzzlePiece16Regular />;
  }
}

function iconOfField(type: string | undefined): ReactElement {
  switch (type) {
    case "checkbox":
      return <CheckboxChecked16Regular />;
    case "choice":
      return <TextBulletList16Regular />;
    case "password":
      return <Password16Regular />;
    case "multiline":
      return <TextAlignLeft16Regular />;
    case "path":
      return <FolderOpen16Regular />;
    default:
      return <TextField16Regular />;
  }
}

/** Icon of a toolbox item. */
export function iconOfItem(p: PaletteItem): ReactElement {
  if (p.kind === "field") return iconOfField(p.fieldType);
  if (p.kind === "text") return p.textStyle === "heading" ? <TextFont16Regular /> : <TextT16Regular />;
  if (p.kind === "columns") return p.columnCount === 3 ? <LayoutColumnThree16Regular /> : <LayoutColumnTwo16Regular />;
  const k: BlockKind = p.kind;
  return iconOfNode({ kind: k, raw: {}, columns: [], field: undefined, part: p.part } as unknown as BlockNode);
}

/** Names of blocks for tooltips, chips and announcements. */
export function useNames() {
  const t = useT();
  const partLabel = (n: BlockNode) => (n.part ? t(`blocks.part.${n.part}`) : n.summary);
  const summaryOf = (n: BlockNode): string => {
    switch (n.kind) {
      case "part":
        return partLabel(n);
      case "spacer":
        return n.summary ? t(`blocks.size.${n.summary}` as never) : "";
      case "columns":
        return t("blocks.summary.columns", { n: n.columns.length });
      case "group":
        return n.summary || t("blocks.summary.group", { n: n.children.length });
      default:
        return n.summary;
    }
  };
  /** "Text: Welcome to the setup", "Field: Server", "Built-in part: ..." */
  const blockName = (n: BlockNode): string => {
    const sum = summaryOf(n);
    const kind = t(`blocks.kind.${n.kind}`);
    return n.kind === "part" ? kind + ": " + sum : sum ? `${kind}: ${sum}` : kind;
  };
  const itemLabel = (p: PaletteItem): string => (p.part === "launchApp" ? t("designer.launch.add") : p.part ? t("blocks.add.part", { name: t(`blocks.part.${p.part}`) }) : t(`designer.tool.${p.id}` as never));
  const itemTip = (p: PaletteItem): string => (p.part === "launchApp" ? t("designer.launch.addTip") : p.part ? t("designer.tool.part.tip", { name: t(`blocks.part.${p.part}`) }) : t(`designer.tool.${p.id}.tip` as never));
  return { partLabel, summaryOf, blockName, itemLabel, itemTip };
}
