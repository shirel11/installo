import { Button, Dialog, DialogActions, DialogBody, DialogContent, DialogSurface, DialogTitle, Menu, MenuDivider, MenuGroup, MenuGroupHeader, MenuItem, MenuItemCheckbox, MenuItemRadio, MenuList, MenuPopover, MenuTrigger, Spinner, Toolbar, ToolbarButton, ToolbarDivider, Tooltip, makeStyles } from "@fluentui/react-components";
import {
  ArrowClockwise20Regular,
  ArrowRedo20Regular,
  ArrowSwap20Regular,
  ArrowUndo20Regular,
  ChevronDown16Regular,
  DocumentAdd20Regular,
  Eye20Regular,
  FolderOpen20Regular,
  History20Regular,
  Image20Regular,
  MoreHorizontal20Regular,
  Play20Regular,
  Save20Regular,
  SaveEdit20Regular,
  ShieldCheckmark20Regular,
  SignOut20Regular,
  Dismiss20Regular,
} from "@fluentui/react-icons";
import { useEffect, useState, type ReactElement } from "react";
import { requestPreview } from "../designer/previewBus";
import type { HostCommandName } from "../host/protocol";
import { canBuild, runBuild } from "../state/buildRunner";
import { useStore, useStudio, useT } from "../state/context";
import { runSandboxTest } from "../state/sandboxRunner";
import { chosenProfile, profileNames } from "../state/profiles";
import { tally } from "../state/problems";
import { BuildConfirm } from "./BuildConfirm";

const useStyles = makeStyles({
  bar: { display: "flex", alignItems: "center", flexWrap: "wrap", gap: "2px", padding: 0, backgroundColor: "transparent" },
});

const base = (path: string): string => path.replace(/\\/g, "/").split("/").pop() ?? path;

/**
 * The one place for the commands of the window: New, Open and Save as icons, Build (the one primary button), Test in Sandbox, Test UI,
 * and a More menu for the rarely used ones. The file commands exist only when the host announced them (`installo/hostState`): the desktop
 * app does, the IDE hosts own their files themselves. Keys: Ctrl+B builds here; Ctrl+N, Ctrl+O, Ctrl+S, Ctrl+Z and Ctrl+Y belong to the host.
 */
export function CommandBar({ narrow }: { narrow: boolean }) {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const [confirmBuild, setConfirmBuild] = useState(false);
  const [confirmTest, setConfirmTest] = useState(false);
  // Problems of the document itself: a build's own problems must not make the next build ask "build with problems?".
  const counts = tally(s.problems.filter((p) => p.source !== "build"));
  const profiles = profileNames(s.doc);
  const profile = chosenProfile(s);
  const hasProject = s.project.hasProject;
  const server = canBuild(store);
  const building = s.build.status === "running";
  const testing = s.sandbox.status === "running";
  const has = (c: HostCommandName): boolean => s.host.commands.includes(c);
  const host = (c: HostCommandName, extra?: { path?: string; value?: boolean }) => () => store.client.hostCommand(c, extra);

  const startBuild = () => {
    store.noteAttempt();
    // Errors in the document: ask before building a package that will probably be wrong.
    if (counts.errors > 0) setConfirmBuild(true);
    else void runBuild(store);
  };

  // Ctrl+B builds, the same as the Build button.
  useEffect(() => {
    if (!hasProject) return;
    const onKey = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && !e.shiftKey && !e.altKey && e.key.toLowerCase() === "b" && server && !building) {
        e.preventDefault();
        startBuild();
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  });

  /** An icon button with a name for screen readers and a tooltip that adds the shortcut. */
  const iconButton = (name: string, shortcut: string | undefined, icon: ReactElement, command: HostCommandName, disabled = false) => (
    <Tooltip content={shortcut ? `${name} (${shortcut})` : name} relationship="description">
      <ToolbarButton aria-label={name} aria-keyshortcuts={shortcut?.replace("Ctrl", "Control")} icon={icon} disabled={disabled} onClick={host(command)} />
    </Tooltip>
  );

  const fileGroup = has("new") || has("open") || has("save");
  const buildButton = (
    <ToolbarButton appearance="primary" icon={<Play20Regular />} disabledFocusable={!server || building} aria-keyshortcuts="Control+B" onClick={startBuild}>
      {building ? t("build.runningShort") : t("shell.buildMsi")}
    </ToolbarButton>
  );
  // Only a project that defines profiles has the menu. "" is the default values.
  const profileMenu = profiles.length > 0 && (
    <Menu checkedValues={{ profile: [profile ?? ""] }} onCheckedValueChange={(_, d) => store.setProfile(d.checkedItems[0] || undefined)}>
      <MenuTrigger disableButtonEnhancement>
        <Tooltip content={t("bar.profileTip")} relationship="description">
          <ToolbarButton aria-label={t("bar.profileMenu")} disabledFocusable={building}>
            {t("bar.profile", { name: "" })}{profile ? <bdi className="ltr">{profile}</bdi> : t("bar.profileDefault")}
            <ChevronDown16Regular />
          </ToolbarButton>
        </Tooltip>
      </MenuTrigger>
      <MenuPopover>
        <MenuList>
          <MenuGroup>
            <MenuGroupHeader>{t("bar.profileHeader")}</MenuGroupHeader>
            <MenuItemRadio name="profile" value="">{t("bar.profileDefault")}</MenuItemRadio>
            {profiles.map((name) => (
              <MenuItemRadio key={name} name="profile" value={name}><bdi className="ltr">{name}</bdi></MenuItemRadio>
            ))}
          </MenuGroup>
        </MenuList>
      </MenuPopover>
    </Menu>
  );
  const sandboxLabel = testing ? t("bar.sandboxRunning") : t("bar.sandbox");
  const sandboxButton = (
    <ToolbarButton icon={testing ? <Spinner size="tiny" /> : <ShieldCheckmark20Regular />} disabledFocusable={!server || building || testing} aria-label={sandboxLabel} onClick={() => setConfirmTest(true)}>
      {narrow ? undefined : sandboxLabel}
    </ToolbarButton>
  );
  const testUiButton = (
    <ToolbarButton
      icon={<Eye20Regular />}
      aria-label={t("shell.testUi")}
      onClick={() => {
        // The preview needs the visual view (the designer is not there in the YAML view).
        if (s.viewMode === "yaml") store.setViewMode("visual");
        store.navigatePage("experience");
        requestPreview();
      }}
    >
      {narrow ? undefined : t("shell.testUi")}
    </ToolbarButton>
  );

  const hasMore = has("saveAs") || has("close") || has("undo") || has("redo") || has("diff") || has("preview") || has("autoSave") || has("restartServer") || has("exit") || has("openRecent");

  return (
    <>
      <Toolbar className={styles.bar} aria-label={t("shell.toolbar")} size="medium">
        {has("new") && iconButton(t("bar.new"), "Ctrl+N", <DocumentAdd20Regular />, "new")}
        {has("open") && iconButton(t("bar.open"), "Ctrl+O", <FolderOpen20Regular />, "open")}
        {has("save") && iconButton(t("bar.save"), "Ctrl+S", <Save20Regular />, "save", s.readOnly)}
        {fileGroup && hasProject && <ToolbarDivider />}
        {hasProject && (
          <>
            {server ? (
              <Tooltip content={`${t("bar.buildTip")} (Ctrl+B)`} relationship="description">{buildButton}</Tooltip>
            ) : (
              <Tooltip content={t("shell.buildNoServer")} relationship="description">{buildButton}</Tooltip>
            )}
            {profileMenu}
            <Tooltip content={server ? t("bar.sandboxTip") : t("shell.buildNoServer")} relationship="description">{sandboxButton}</Tooltip>
            <Tooltip content={t("designer.testUi.tip")} relationship="description">{testUiButton}</Tooltip>
          </>
        )}
        {hasMore && (
          <Menu checkedValues={{ options: s.host.autoSave ? ["autoSave"] : [] }} onCheckedValueChange={(_, d) => store.client.hostCommand("autoSave", { value: d.checkedItems.includes("autoSave") })}>
            <MenuTrigger disableButtonEnhancement>
              <Tooltip content={t("bar.more")} relationship="label">
                <ToolbarButton icon={<MoreHorizontal20Regular />} />
              </Tooltip>
            </MenuTrigger>
            <MenuPopover>
              <MenuList>
                {(has("saveAs") || has("openRecent") || has("close")) && (
                  <MenuGroup>
                    <MenuGroupHeader>{t("bar.groupFile")}</MenuGroupHeader>
                    {has("saveAs") && <MenuItem icon={<SaveEdit20Regular />} secondaryContent="Ctrl+Shift+S" disabled={s.readOnly} onClick={host("saveAs")}>{t("bar.saveAs")}</MenuItem>}
                    {has("openRecent") && (
                      <Menu>
                        <MenuTrigger disableButtonEnhancement>
                          <MenuItem icon={<History20Regular />}>{t("bar.openRecent")}</MenuItem>
                        </MenuTrigger>
                        <MenuPopover>
                          <MenuList>
                            {s.host.recent.length === 0 && <MenuItem disabled>{t("bar.noRecent")}</MenuItem>}
                            {s.host.recent.map((path) => (
                              <Tooltip key={path} content={path} relationship="description">
                                <MenuItem onClick={host("openRecent", { path })}><bdi className="ltr">{base(path)}</bdi></MenuItem>
                              </Tooltip>
                            ))}
                            {s.host.recent.length > 0 && has("clearRecent") && (
                              <>
                                <MenuDivider />
                                <MenuItem onClick={host("clearRecent")}>{t("bar.clearRecent")}</MenuItem>
                              </>
                            )}
                          </MenuList>
                        </MenuPopover>
                      </Menu>
                    )}
                    {has("close") && <MenuItem icon={<Dismiss20Regular />} secondaryContent="Ctrl+W" onClick={host("close")}>{t("bar.close")}</MenuItem>}
                  </MenuGroup>
                )}
                {(has("undo") || has("redo")) && (
                  <>
                    <MenuDivider />
                    <MenuGroup>
                      <MenuGroupHeader>{t("bar.groupEdit")}</MenuGroupHeader>
                      {has("undo") && <MenuItem icon={<ArrowUndo20Regular />} secondaryContent="Ctrl+Z" onClick={host("undo")}>{t("bar.undo")}</MenuItem>}
                      {has("redo") && <MenuItem icon={<ArrowRedo20Regular />} secondaryContent="Ctrl+Y" onClick={host("redo")}>{t("bar.redo")}</MenuItem>}
                    </MenuGroup>
                  </>
                )}
                {(has("diff") || has("preview")) && (
                  <>
                    <MenuDivider />
                    <MenuGroup>
                      <MenuGroupHeader>{t("bar.groupTools")}</MenuGroupHeader>
                      {has("diff") && <MenuItem icon={<ArrowSwap20Regular />} onClick={host("diff")}>{t("bar.diff")}</MenuItem>}
                      {has("preview") && <MenuItem icon={<Image20Regular />} onClick={host("preview")}>{t("bar.preview")}</MenuItem>}
                    </MenuGroup>
                  </>
                )}
                {(has("autoSave") || has("restartServer") || has("exit")) && <MenuDivider />}
                {has("autoSave") && <MenuItemCheckbox name="options" value="autoSave">{t("bar.autoSave")}</MenuItemCheckbox>}
                {has("restartServer") && <MenuItem icon={<ArrowClockwise20Regular />} onClick={host("restartServer")}>{t("bar.restart")}</MenuItem>}
                {has("exit") && <MenuItem icon={<SignOut20Regular />} secondaryContent="Alt+F4" onClick={host("exit")}>{t("bar.exit")}</MenuItem>}
              </MenuList>
            </MenuPopover>
          </Menu>
        )}
      </Toolbar>
      <BuildConfirm open={confirmBuild} errors={counts.errors} onClose={() => setConfirmBuild(false)} />
      <Dialog open={confirmTest} onOpenChange={(_, d) => !d.open && setConfirmTest(false)}>
        <DialogSurface>
          <DialogBody>
            <DialogTitle>{t("bar.sandboxConfirmTitle")}</DialogTitle>
            <DialogContent>
              <p>{t("bar.sandboxConfirmBody")}</p>
            </DialogContent>
            <DialogActions>
              <Button
                appearance="primary"
                onClick={() => {
                  setConfirmTest(false);
                  store.navigatePage("results");
                  void runSandboxTest(store);
                }}
              >
                {t("bar.sandboxConfirmGo")}
              </Button>
              <Button appearance="secondary" onClick={() => setConfirmTest(false)}>
                {t("bar.cancel")}
              </Button>
            </DialogActions>
          </DialogBody>
        </DialogSurface>
      </Dialog>
    </>
  );
}
