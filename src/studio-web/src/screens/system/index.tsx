// Dispatches a navigation page of System changes to its screen.
import type { PageId } from "../../doc/nav";
import { ComPage, InstancesPage, IisPage, SqlPage } from "./AdvancedPages";
import { CustomActionsPage } from "./CustomActionsPage";
import { DriversPage } from "./DriversPage";
import { FirewallPage } from "./FirewallPage";
import { MiscPage } from "./MiscPage";
import { PermissionsPage } from "./PermissionsPage";
import { RegistryPage } from "./RegistryPage";
import { ScriptsPage } from "./ScriptsPage";
import { ServicesPage } from "./ServicesPage";
import { TasksPage } from "./TasksPage";
import { StepsPage } from "../steps/StepsPage";
import { UpgradesPage } from "./UpgradesPage";

/** The screen of a System changes page. */
export function SystemPage({ id }: { id: PageId }) {
  switch (id) {
    case "services":
      return <ServicesPage />;
    case "registry":
      return <RegistryPage />;
    case "firewall":
      return <FirewallPage />;
    case "tasks":
      return <TasksPage />;
    case "permissions":
      return <PermissionsPage />;
    case "scripts":
      return <ScriptsPage />;
    case "drivers":
      return <DriversPage />;
    case "upgrades":
      return <UpgradesPage />;
    case "steps":
      return <StepsPage />;
    case "iis":
      return <IisPage />;
    case "sql":
      return <SqlPage />;
    case "com":
      return <ComPage />;
    case "misc":
      return <MiscPage />;
    case "instances":
      return <InstancesPage />;
    case "customActions":
      return <CustomActionsPage />;
    default:
      return <ServicesPage />;
  }
}
