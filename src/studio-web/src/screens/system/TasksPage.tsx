import { Grid, Screen } from "../../components/layout";
import { TextField } from "../../components/fields";
import { useT } from "../../state/context";
import { choiceGroup } from "../../state/references";
import { str, useInstalledFiles } from "./kit";
import { ListSection } from "./parts";

/** Scheduled tasks: a task folder and name, and the Task Scheduler XML file that defines it. */
export function TasksPage() {
  const t = useT();
  const xml = useInstalledFiles(/\.xml$/i);
  const defs = [choiceGroup("task-defs", t("pick.task.files"), xml, t("pick.task.files"), "file")];
  return (
    <Screen title={t("nav.tasks")} intro={t("page.tasks.intro")}>
      <ListSection
        section="scheduledTasks"
        title={t("task.section")}
        emptyText={t("task.empty")}
        addLabel={t("task.add")}
        newItem={() => ({ path: "", definition: "" })}
        cardTitle={(it, i) => str(it.path) || t("task.card", { n: i + 1 })}
        summary={(it) => (str(it.definition) ? t("task.sum", { file: str(it.definition) }) : undefined)}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(_, i) => (
          <Grid>
            <TextField path={["scheduledTasks", i, "path"]} label={t("task.path")} helpKey="help.scheduledTasks.path" ltr required placeholder="\Acme\Updater" />
            <TextField path={["scheduledTasks", i, "definition"]} label={t("task.definition")} helpKey="help.scheduledTasks.definition" ltr required placeholder="tasks/updater.xml" choices={defs} choicesOnly />
          </Grid>
        )}
      </ListSection>
    </Screen>
  );
}
