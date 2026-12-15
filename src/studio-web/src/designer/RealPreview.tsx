import { Button, Dialog, DialogActions, DialogBody, DialogContent, DialogSurface, DialogTitle, DialogTrigger, makeStyles } from "@fluentui/react-components";
import { Dismiss16Regular } from "@fluentui/react-icons";
import { useT } from "../state/context";
import { PreviewPane } from "../screens/experience/PreviewPane";
import { PREVIEW_PAGE } from "../screens/experience/flow";
import type { EditorTarget } from "./types";

/** Page id pattern of the schema (`page.id`): the server only draws custom pages with a valid id. */
const PAGE_ID = /^[A-Za-z_][A-Za-z0-9_]{0,71}$/;

const useStyles = makeStyles({
  surface: { maxWidth: "min(960px, 94vw)", width: "960px" },
});

/** The pixel-exact picture the server draws with the real installer UI, to compare with the designer. */
export function RealPreview({ target, name, open, onOpenChange }: { target: EditorTarget; name: string; open: boolean; onOpenChange: (open: boolean) => void }) {
  const t = useT();
  const styles = useStyles();
  const page = target.kind === "standard" ? PREVIEW_PAGE[target.name] : PAGE_ID.test(target.page.id) ? `custom:${target.page.id}` : undefined;
  return (
    <Dialog open={open} onOpenChange={(_, d) => onOpenChange(d.open)}>
      <DialogSurface className={styles.surface}>
        <DialogBody>
          <DialogTitle
            action={
              <DialogTrigger action="close">
                <Button appearance="subtle" aria-label={t("designer.preview.close")} icon={<Dismiss16Regular />} />
              </DialogTrigger>
            }
          >
            {t("designer.preview.title", { name })}
          </DialogTitle>
          <DialogContent>{page ? <PreviewPane page={page} pageName={name} /> : <p>{t("designer.preview.noId")}</p>}</DialogContent>
          <DialogActions>
            <DialogTrigger disableButtonEnhancement>
              <Button appearance="secondary">{t("designer.preview.close")}</Button>
            </DialogTrigger>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}
