// The one place that draws the input for "a file from the installed files": the value input of the action cards (with its usual suggestions) and the shared
// "Installed file" picker (search and folder tree) next to it. Swap the body of this component to change both at once.
import type { ComponentProps } from "react";
import { InstalledFilePicker } from "../components/InstalledFilePicker";
import { ActionValue } from "./ButtonProperties";

export type InstalledFileInputProps = Omit<ComponentProps<typeof ActionValue>, "refType">;

/** An install-relative path, such as `docs/ReleaseNotes.html`. */
export function InstalledFileInput(props: InstalledFileInputProps) {
  return (
    <>
      <ActionValue {...props} refType="file" />
      <div>
        <InstalledFilePicker onPick={props.onCommit} />
      </div>
    </>
  );
}
