// The title and the subtitle a screen shows: the YAML text, or the built-in text of the native UI. On the welcome screen they are the parts `title` and `subtitle` of the flow.
import type { Env } from "./env";
import type { ReplicaStringKey } from "./strings";

export function screenTexts(env: Pick<Env, "screen" | "S" | "props" | "ex">): { title: string; sub: string; titleKey?: ReplicaStringKey; subKey?: ReplicaStringKey } {
  const { screen, S, props } = env;
  const action = props.action ?? "install";
  const pick = <T extends string>(a: T, b: T, c: T): T => (action === "repair" ? b : action === "remove" ? c : a);
  let title = "";
  let sub = "";
  let titleKey: ReplicaStringKey | undefined;
  let subKey: ReplicaStringKey | undefined;
  switch (screen.screen) {
    case "welcome":
      title = S.welcomeTitle;
      sub = props.oldVersion !== undefined ? S.upgradeText : S.welcomeText;
      titleKey = "welcomeTitle";
      subKey = props.oldVersion !== undefined ? "upgradeText" : "welcomeText";
      break;
    case "license":
      title = S.licenseTitle;
      sub = S.licenseSub;
      titleKey = "licenseTitle";
      subKey = "licenseSub";
      break;
    case "folder":
      title = S.folderTitle;
      sub = S.folderSub;
      titleKey = "folderTitle";
      subKey = "folderSub";
      break;
    case "ready":
      title = pick(S.readyTitle, S.readyRepairTitle, S.readyRemoveTitle);
      sub = pick(S.readySub, S.readyRepairSub, S.readyRemoveSub);
      titleKey = pick("readyTitle", "readyRepairTitle", "readyRemoveTitle");
      subKey = pick("readySub", "readyRepairSub", "readyRemoveSub");
      break;
    case "maint":
      title = S.maintTitle;
      sub = S.maintSub;
      titleKey = "maintTitle";
      subKey = "maintSub";
      break;
    case "progress":
      title = pick(S.progressInstall, S.progressRepair, S.progressRemove);
      sub = S.progressSub;
      titleKey = pick("progressInstall", "progressRepair", "progressRemove");
      subKey = "progressSub";
      break;
    case "finish":
      title = pick(S.doneInstall, S.doneRepair, S.doneRemove);
      sub = S.doneSub;
      titleKey = pick("doneInstall", "doneRepair", "doneRemove");
      subKey = "doneSub";
      break;
    case "fail":
      title = S.failTitle;
      sub = S.failSub;
      titleKey = "failTitle";
      subKey = "failSub";
      break;
    case "cancel":
      title = S.cancelledTitle;
      sub = S.cancelledSub;
      titleKey = "cancelledTitle";
      subKey = "cancelledSub";
      break;
    case "custom":
      return { title: env.ex(screen.title), sub: env.ex(screen.description) };
  }
  // The built-in subtitle stays, also on a screen with blocks, until `description` is written (an empty one removes it).
  const own = screen.descriptionSet ?? screen.description !== "";
  return { title: screen.title ? env.ex(screen.title) : title, sub: own ? env.ex(screen.description) : sub, titleKey, subKey };
}
