import { ALL_PAGES } from "../doc/nav";
import { runBuild, runValidate } from "../state/buildRunner";
import { composeEdits } from "../doc/yamlDoc";
import type { TFunction } from "../i18n";
import type { StudioState, StudioStore } from "../state/store";
import { newGuid } from "../screens/guid";

export interface Command {
  id: string;
  title: string;
  group: "screen" | "action" | "view" | "language";
  keywords?: string;
  run: () => void;
}

/** Every action and every screen, for the command palette. */
export function buildCommands(store: StudioStore, state: StudioState, t: TFunction): Command[] {
  const cmds: Command[] = [];
  for (const page of ALL_PAGES) {
    cmds.push({ id: `go.${page.id}`, title: t("cmd.goto", { screen: t(page.title) }), group: "screen", run: () => store.navigatePage(page.id) });
  }
  cmds.push(
    { id: "build.run", title: t("cmd.build"), group: "action", keywords: "msi package", run: () => void runBuild(store) },
    { id: "build.validate", title: t("cmd.validate"), group: "action", keywords: "check", run: () => void runValidate(store) },
    { id: "files.addFolder", title: t("cmd.addFolder"), group: "action", run: () => { store.navigatePage("files"); store.client.pickFiles("folder", true).then((paths) => store.addPickedSources(paths)); } },
    { id: "files.addRule", title: t("cmd.addFileRule"), group: "action", run: () => { store.navigatePage("files"); store.edit((d) => d.insertItem(["files"], { source: "publish/" })); } },
    { id: "shortcuts.add", title: t("cmd.addShortcut"), group: "action", run: () => { store.navigatePage("shortcuts"); store.edit((d) => d.insertItem(["shortcuts"], { name: t("shortcuts.newName"), target: "App.exe" })); } },
    { id: "product.genGuid", title: t("cmd.generateUpgradeCode"), group: "action", keywords: "guid upgrade", run: () => store.navigate("product", ["product", "upgradeCode"]) },
    { id: "advanced.toggle", title: state.showAdvanced ? t("cmd.hideAdvanced") : t("cmd.showAdvanced"), group: "action", run: () => store.setAdvanced(!state.showAdvanced) },
    { id: "yaml.reveal", title: t("cmd.revealYaml"), group: "action", run: () => store.client.revealText(0) },
    { id: "problems.toggle", title: t("cmd.toggleProblems"), group: "action", run: () => store.setProblemsOpen(!state.problemsOpen) },
    { id: "view.visual", title: t("cmd.viewVisual"), group: "view", run: () => store.setViewMode("visual") },
    { id: "view.yaml", title: t("cmd.viewYaml"), group: "view", run: () => store.setViewMode("yaml") },
    { id: "view.split", title: t("cmd.viewSplit"), group: "view", run: () => store.setViewMode("split") },
    { id: "lang.he", title: t("cmd.langHe"), group: "language", run: () => store.setLocale("he") },
    { id: "lang.en", title: t("cmd.langEn"), group: "language", run: () => store.setLocale("en") },
  );
  if (!state.project.product.upgradeCode && state.project.hasProject) {
    cmds.push({ id: "product.setGuid", title: t("cmd.setUpgradeCode"), group: "action", run: () => store.edit((d) => d.set(["product", "upgradeCode"], newGuid())) });
  }
  void composeEdits;
  return cmds;
}
