import { Button, Switch, makeStyles } from "@fluentui/react-components";
import { Folder16Regular } from "@fluentui/react-icons";
import { EmptyState } from "../../components/EmptyState";
import { Guide } from "../../components/Guide";
import { Grid, Section } from "../../components/layout";
import { HelpButton, TextField } from "../../components/fields";
import { ArrowSync20Regular } from "@fluentui/react-icons";
import { useStore, useStudio, useT } from "../../state/context";
import { space } from "../../theme/tokens";
import { useSystemStyles } from "../system/parts";

const useStyles = makeStyles({
  row: { display: "flex", alignItems: "center", gap: space.s1 },
  links: { display: "flex", gap: space.s2, flexWrap: "wrap" },
});

/** Built-in updates: where the feed is, which channel the product follows, and the key that verifies the feed. */
export function UpdatesSection() {
  const t = useT();
  const store = useStore();
  const { doc } = useStudio();
  const sys = useSystemStyles();
  const styles = useStyles();
  const v = doc.get(["updates", "checkOnStart"]);
  const checkOnStart = typeof v === "boolean" ? v : true;
  const on = doc.has(["updates"]);
  const browse = () => store.client.pickFiles("file", false).then((r) => r[0] && store.setField(["updates", "publicKey"], r[0]));
  return (
    <Section title={t("upd.section")} description={t("upd.sectionText")}>
      <Guide id="updates" open={!on} purpose={t("guide.updates.purpose")} when={t("guide.updates.when")} steps={[t("guide.updates.step1"), t("guide.updates.step2"), t("guide.updates.step3"), t("guide.updates.step4")]} skip={t("guide.updates.skip")} learnMore="updates.md" />
      {!on && <EmptyState icon={<ArrowSync20Regular />} text={t("upd.empty")} />}
      <Grid>
        <TextField path={["updates", "feed"]} label={t("upd.feed")} helpKey="help.updates.feed" hint={t("upd.feedHint")} ltr type="url" placeholder="https://example.com/acme/feed.json" />
        <TextField path={["updates", "channel"]} label={t("upd.channel")} helpKey="help.updates.channel" hint={t("upd.channelHint")} ltr placeholder="stable" />
        <TextField
          path={["updates", "publicKey"]}
          label={t("upd.key")}
          helpKey="help.updates.publicKey"
          hint={t("upd.keyHint")}
          ltr
          placeholder="keys/update-public.pem"
          contentAfter={<Button appearance="transparent" size="small" icon={<Folder16Regular />} aria-label={t("tool.browseFor", { name: t("upd.key") })} onClick={() => void browse()} />}
        />
      </Grid>
      <div className={styles.row} data-path="updates.checkOnStart" onFocus={() => store.setActivePath(["updates", "checkOnStart"])}>
        <Switch
          label={t("upd.checkOnStart")}
          checked={checkOnStart}
          onChange={(_, d) => store.edit((x) => (d.checked ? (x.has(["updates", "checkOnStart"]) ? x.remove(["updates", "checkOnStart"]) : []) : x.set(["updates", "checkOnStart"], false)))}
        />
        <HelpButton path={["updates", "checkOnStart"]} helpKey="help.updates.checkOnStart" label={t("upd.checkOnStart")} />
      </div>
      <p className={sys.note}>{t("upd.privateKey")}</p>
      <div className={styles.links}>
        <Button appearance="transparent" onClick={() => store.navigatePage("tools")}>{t("upd.publishLink")}</Button>
      </div>
    </Section>
  );
}
