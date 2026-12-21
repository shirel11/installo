// "Add a jump": the same thing as drawing an arrow from the card's dot, as a menu that works with the keyboard and needs no aim.
import { Button, Menu, MenuGroup, MenuGroupHeader, MenuItem, MenuList, MenuPopover, MenuTrigger, Tooltip } from "@fluentui/react-components";
import { ArrowForward16Regular } from "@fluentui/react-icons";
import { gotoScreens } from "../../../screens/experience/actions";
import { keyOfScreen } from "../../../screens/experience/board";
import { canConnect, connectGoto } from "../../../screens/experience/boardEdits";
import { readPages } from "../../../screens/experience/flow";
import { useT } from "../../../state/context";
import type { StringKey } from "../../../i18n/en";
import { useBoard } from "../types";

/** A menu of the screens this one may jump to on Next; picking one writes `{ on: next, goto }`. Renders nothing when the screen cannot jump. */
export function JumpMenu({ screenKey, name }: { screenKey: string; name: string }) {
  const t = useT();
  const { raw, edit, notify } = useBoard();
  const pages = readPages(raw);
  // The features screen is in the flow only when the project has features to choose; a jump to it would do nothing otherwise.
  const f = raw.features;
  const hasFeatures = Array.isArray(f) ? f.length > 0 : f !== null && typeof f === "object" && Object.keys(f).length > 0;
  const targets = gotoScreens(raw)
    .filter((value) => value !== "features" || hasFeatures)
    .map((value) => ({ value, key: keyOfScreen(value, pages) }))
    .filter((x): x is { value: string; key: string } => x.key !== undefined && canConnect(raw, screenKey, x.key) === undefined);
  if (targets.length === 0) return null;
  const labelOf = (key: string, value: string): string => {
    if (key.startsWith("custom:")) return pages[Number(key.slice("custom:".length))]?.title || value;
    return key === "features" ? t("designer.flow.features") : t(`experience.page.${key}` as StringKey);
  };
  const label = t("board.card.jump", { name });
  return (
    <Menu>
      <MenuTrigger disableButtonEnhancement>
        <Tooltip content={label} relationship="label">
          <Button size="small" appearance="subtle" className="nodrag" icon={<ArrowForward16Regular />} aria-label={label} data-board-jump="" onClick={(e) => e.stopPropagation()} />
        </Tooltip>
      </MenuTrigger>
      <MenuPopover onClick={(e) => e.stopPropagation()} onDoubleClick={(e) => e.stopPropagation()}>
        <MenuList>
          <MenuGroup>
            <MenuGroupHeader>{t("board.card.jump.head")}</MenuGroupHeader>
            {targets.map(({ key, value }) => (
              <MenuItem
                key={key}
                onClick={() => {
                  const b = connectGoto(raw, screenKey, key);
                  if (!b) return;
                  edit(b);
                  notify(t("board.card.jump.done", { from: name, to: labelOf(key, value) }));
                }}
              >
                {labelOf(key, value)}
              </MenuItem>
            ))}
          </MenuGroup>
        </MenuList>
      </MenuPopover>
    </Menu>
  );
}
