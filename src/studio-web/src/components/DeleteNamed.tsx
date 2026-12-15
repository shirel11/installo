import { Button, Dialog, DialogActions, DialogBody, DialogContent, DialogSurface, DialogTitle } from "@fluentui/react-components";
import { Delete16Regular } from "@fluentui/react-icons";
import { useState } from "react";
import { useStore, useT } from "../state/context";
import { removeWithRefs, type NamedSection } from "../state/refEdits";
import { IconButton } from "./IconButton";

/**
 * The remove button of a variable, asset or text key. An unused entry is removed at once; one that is referenced asks first,
 * naming the number of uses, and offers to remove it together with those references.
 */
export function DeleteNamed({ section, name, uses, label }: { section: NamedSection; name: string; uses: number; label: string }) {
  const store = useStore();
  const t = useT();
  const [open, setOpen] = useState(false);
  const remove = (clearRefs: boolean) => store.edit((d) => removeWithRefs(d, section, name, clearRefs));
  return (
    <>
      <IconButton label={label} icon={<Delete16Regular />} onClick={() => (uses > 0 ? setOpen(true) : remove(false))} />
      <Dialog open={open} onOpenChange={(_, v) => setOpen(v.open)}>
        <DialogSurface>
          <DialogBody>
            <DialogTitle>{t("delete.usedTitle", { name })}</DialogTitle>
            <DialogContent>
              <p>{t("delete.usedBody", { name, count: uses })}</p>
            </DialogContent>
            <DialogActions>
              <Button appearance="secondary" onClick={() => setOpen(false)}>
                {t("common.cancel")}
              </Button>
              <Button
                appearance="primary"
                onClick={() => {
                  setOpen(false);
                  remove(true);
                }}
              >
                {t("delete.clearRefs", { count: uses })}
              </Button>
            </DialogActions>
          </DialogBody>
        </DialogSurface>
      </Dialog>
    </>
  );
}
