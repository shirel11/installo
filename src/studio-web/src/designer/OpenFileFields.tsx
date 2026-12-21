// "Open a file" of an action card: where the file comes from. Two clear choices: a file from the installed files (a path inside the install folder,
// after a successful install) and a file carried in the installer (an asset, written as `open: ${asset:Name}`, on any screen).
import { Button, Radio, RadioGroup, Select, makeStyles, tokens } from "@fluentui/react-components";
import { Add16Regular, Warning16Regular } from "@fluentui/react-icons";
import { useState } from "react";
import { FieldShell } from "../components/fields";
import { str } from "../doc/model";
import { composeEdits } from "../doc/yamlDoc";
import { useStore, useStudio, useT } from "../state/context";
import { assetNameOf, assetNames, assetRef, fileSourceOf, openFileProblem, type FileSource } from "../screens/experience/openFile";
import type { Rule } from "../screens/experience/actions";
import type { ScreenModel } from "../screens/experience/blocks";
import { normSource } from "../screens/autoDetect";
import { uniqueKey } from "../screens/values/ValuesScreen";
import { InstalledFileInput } from "./InstalledFileInput";
import { useController } from "./useController";

const useStyles = makeStyles({
  root: { display: "flex", flexDirection: "column", gap: "8px", minWidth: 0 },
  radios: { display: "flex", flexDirection: "column", gap: "2px" },
  note: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
  warn: { display: "flex", gap: "4px", alignItems: "flex-start", margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorPaletteDarkOrangeForeground1 },
  row: { display: "flex", gap: "6px", alignItems: "center", flexWrap: "wrap" },
  grow: { flex: "1 1 120px", minWidth: 0 },
});

const at = (rule: Rule, key: string) => [...rule.path, key];

/** The source choice, the picker of that source, and the inline warning when the value is neither. */
export function OpenFileFields({ rule, screen }: { rule: Rule; screen: ScreenModel["screen"] }) {
  const t = useT();
  const store = useStore();
  const ctl = useController();
  const styles = useStyles();
  const { project } = useStudio();
  const value = str(rule.raw.open);
  const installedOk = screen === "finish";
  // A source chosen but not filled in yet lives here: an empty value does not say which one it is.
  const [chosen, setChosen] = useState<FileSource | undefined>(undefined);
  const source: FileSource = fileSourceOf(value) ?? chosen ?? (installedOk ? "installed" : "bundled");
  const assets = assetNames(project.raw);
  const asset = assetNameOf(value);
  const problem = openFileProblem(value, assets);

  const choose = (next: FileSource) => {
    if (next === source) return;
    setChosen(next);
    // The value of the other source is not a value of this one: it goes (the card keeps the rule, the field asks again).
    if (fileSourceOf(value) !== undefined) {
      ctl.history.boundary();
      store.setField(at(rule, "open"), "");
    }
  };
  const pickAsset = (name: string) => {
    if (name === "") return;
    ctl.history.boundary();
    store.setField(at(rule, "open"), assetRef(name));
  };
  /** The file picker adds an entry to `assets:` and points the rule at it, as one edit (one undo). */
  const addAsset = async () => {
    const picked = (await store.client.pickFiles("file", false))[0];
    if (!picked) return;
    const file = normSource(picked, false);
    const base = file.split("/").pop()!.replace(/\.[^.]*$/, "");
    let name = "";
    ctl.history.boundary();
    store.edit((d) =>
      composeEdits(d.text, [
        (x) => {
          const now = x.get(["assets"]);
          const keys = now !== null && typeof now === "object" && !Array.isArray(now) ? Object.keys(now) : [];
          name = uniqueKey(base, keys);
          return keys.length > 0 ? x.insertKey(["assets"], name, file) : x.set(["assets"], { [name]: file });
        },
        (x) => x.set(at(rule, "open"), assetRef(name)),
      ]),
    );
  };

  const problemText = (() => {
    if (source === "installed" && !installedOk && value !== "") return t("designer.actions.why.openFile");
    if (problem === "unknownAsset") return t("designer.open.problem.unknownAsset", { name: asset ?? "" });
    if (problem === "mixedAsset") return t("designer.open.problem.mixedAsset");
    if (problem === "notRelative") return t("designer.open.problem.notRelative");
    return undefined;
  })();

  return (
    <div className={styles.root} data-open-file="">
      <RadioGroup className={styles.radios} aria-label={t("designer.open.source")} value={source} onChange={(_, d) => choose(d.value as FileSource)}>
        <Radio value="installed" disabled={!installedOk} label={t("designer.open.source.installed")} data-open-source="installed" />
        <Radio value="bundled" label={t("designer.open.source.bundled")} data-open-source="bundled" />
      </RadioGroup>
      {!installedOk && <p className={styles.note}>{t("designer.open.installedFinishOnly")}</p>}
      {source === "installed" ? (
        <>
          <InstalledFileInput path={at(rule, "open")} label={t("designer.actions.file.path")} placeholder="docs/ReleaseNotes.html" value={value} requiredText={t("designer.actions.file.required")} onCommit={(v) => {
            ctl.history.boundary();
            store.setField(at(rule, "open"), v);
          }} />
          <p className={styles.note}>{t("designer.actions.file.hint")}</p>
        </>
      ) : (
        <>
          <FieldShell path={at(rule, "open")} label={t("designer.open.asset")} required message={value === "" ? t("designer.open.asset.required") : undefined}>
            <div className={styles.row}>
              <Select className={styles.grow} aria-label={t("designer.open.asset")} value={asset ?? ""} onChange={(_, d) => pickAsset(d.value)} data-open-asset="">
                <option value="">{t("designer.open.asset.choose")}</option>
                {asset !== undefined && !assets.includes(asset) && <option value={asset}>{asset}</option>}
                {assets.map((a) => (
                  <option key={a} value={a}>
                    {a}
                  </option>
                ))}
              </Select>
              <Button size="small" appearance="outline" icon={<Add16Regular />} onClick={() => void addAsset()} data-open-asset-add="">
                {t("designer.open.asset.add")}
              </Button>
            </div>
          </FieldShell>
          <p className={styles.note}>{t("designer.open.bundled.hint")}</p>
        </>
      )}
      {problemText && (
        <p className={styles.warn} role="note" data-open-problem={problem ?? "installed"}>
          <Warning16Regular />
          {problemText}
        </p>
      )}
    </div>
  );
}
