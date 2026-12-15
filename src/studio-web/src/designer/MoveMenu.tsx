import { Button, Menu, MenuItem, MenuList, MenuPopover, MenuTrigger, Tooltip } from "@fluentui/react-components";
import { ArrowMoveRegular } from "@fluentui/react-icons";
import type { ReactElement } from "react";
import { useT } from "../state/context";
import type { BlockNode } from "../screens/experience/blocks";
import { useController } from "./useController";

/** "Move to...": the non-drag way to put a block into another group or column, or back to the top level of the screen. */
export function MoveMenu({ node, trigger }: { node: BlockNode; trigger?: (props: { disabled: boolean }) => ReactElement }) {
  const ctl = useController();
  const t = useT();
  const targets = ctl.destinations(node);
  const label = (c: (typeof targets)[number]): string => {
    if (!c.owner) return t("designer.moveTo.screen");
    if (c.owner.kind === "group") return t("designer.moveTo.group", { name: c.owner.summary || t("blocks.kind.group") });
    return t("designer.moveTo.column", { n: (c.column ?? 0) + 1, name: ctl.blockName(c.owner) });
  };
  const disabled = targets.length === 0;
  return (
    <Menu>
      <MenuTrigger disableButtonEnhancement>
        {trigger ? (
          trigger({ disabled })
        ) : (
          <Tooltip content={t("designer.moveTo")} relationship="label">
            <Button appearance="subtle" size="small" icon={<ArrowMoveRegular />} aria-label={t("designer.moveTo")} disabled={disabled} />
          </Tooltip>
        )}
      </MenuTrigger>
      <MenuPopover>
        <MenuList>
          {targets.map((c) => (
            <MenuItem key={c.key} onClick={() => {
                ctl.focusLater(ctl.moveTo(node, c));
              }}>
              {label(c)}
            </MenuItem>
          ))}
        </MenuList>
      </MenuPopover>
    </Menu>
  );
}
