import { Button, Tooltip } from "@fluentui/react-components";
import type { MouseEventHandler, ReactElement } from "react";

export interface IconButtonProps {
  /** Tooltip text and accessible name. Required: an icon alone says nothing to a screen reader. */
  label: string;
  icon: ReactElement;
  onClick?: MouseEventHandler<HTMLButtonElement>;
  disabled?: boolean;
  appearance?: "subtle" | "transparent" | "outline" | "secondary";
  size?: "small" | "medium";
  className?: string;
}

/** Icon-only button with a mandatory tooltip and aria-label. */
export function IconButton({ label, icon, appearance = "subtle", size = "small", ...rest }: IconButtonProps) {
  return (
    <Tooltip content={label} relationship="label">
      <Button {...rest} appearance={appearance} size={size} icon={icon} aria-label={label} />
    </Tooltip>
  );
}
