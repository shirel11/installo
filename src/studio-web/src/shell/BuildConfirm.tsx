import { Button, Dialog, DialogActions, DialogBody, DialogContent, DialogSurface, DialogTitle } from "@fluentui/react-components";
import { runBuild } from "../state/buildRunner";
import { useStore, useT } from "../state/context";

/** Asked when "Build MSI" is pressed while the document has errors: fix them first (the Problems panel takes the focus) or build anyway. */
export function BuildConfirm({ open, errors, onClose }: { open: boolean; errors: number; onClose: () => void }) {
  const store = useStore();
  const t = useT();
  return (
    <Dialog open={open} onOpenChange={(_, d) => !d.open && onClose()}>
      <DialogSurface>
        <DialogBody>
          <DialogTitle>{t("build.confirmTitle")}</DialogTitle>
          <DialogContent>
            <p>{t("build.confirmBody", { count: errors })}</p>
          </DialogContent>
          <DialogActions>
            <Button
              appearance="primary"
              onClick={() => {
                onClose();
                store.focusProblems();
              }}
            >
              {t("build.confirmFix")}
            </Button>
            <Button
              appearance="secondary"
              onClick={() => {
                onClose();
                void runBuild(store);
              }}
            >
              {t("build.confirmAnyway")}
            </Button>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}
