import { Button, Checkbox, Input, makeStyles, tokens } from "@fluentui/react-components";
import { AppGeneric20Regular, Add16Regular, Delete16Regular, Folder16Regular, Wand16Regular } from "@fluentui/react-icons";
import { useEffect, useRef, useState } from "react";
import { FieldRow } from "../components/fields";
import { InstalledFilePicker } from "../components/InstalledFilePicker";
import { ItemCard, ItemList } from "../components/ItemCard";
import { Advanced, Grid, Only, Screen, Section } from "../components/layout";
import { space, typeScale } from "../theme/tokens";
import { useImage } from "./content/useImage";
import { composeEdits } from "../doc/yamlDoc";
import type { ShortcutItem } from "../doc/model";
import { useStore, useStudio, useT } from "../state/context";
import { isFolderSource, joinPath, normTarget, scanFolder } from "./autoDetect";
import { ContextMenuSection, FileAssociationsSection, ProtocolsSection } from "./system/fileTypes";

const useStyles = makeStyles({
  preview: { display: "flex", gap: space.s4, flexWrap: "wrap" },
  tile: { display: "flex", flexDirection: "column", alignItems: "center", gap: space.s1, width: "92px", textAlign: "center", ...typeScale.caption },
  icon: { width: "40px", height: "40px", display: "grid", placeItems: "center", borderRadius: tokens.borderRadiusMedium, backgroundColor: tokens.colorNeutralBackground3 },
  frame: { borderRadius: tokens.borderRadiusMedium, padding: space.s2, minWidth: "130px", backgroundColor: tokens.colorNeutralBackground2 },
  cap: { margin: `0 0 ${space.s1}`, color: tokens.colorNeutralForeground2, ...typeScale.caption },
  actions: { display: "flex", gap: space.s2, flexWrap: "wrap", alignItems: "center" },
  hint: { margin: 0, color: tokens.colorNeutralForeground2, ...typeScale.body },
  checks: { display: "flex", gap: space.s4, flexWrap: "wrap" },
  suggest: { display: "flex", flexDirection: "column", gap: space.s3, padding: space.s4, borderRadius: tokens.borderRadiusMedium, backgroundColor: tokens.colorNeutralBackground2 },
  body: { margin: 0, ...typeScale.body },
  mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
});

type Loc = "desktop" | "startMenu" | "startup";
const locOf = (s: ShortcutItem): Loc => (s.location === "desktop" || s.location === "startup" ? s.location : "startMenu");

/** Entries with the same name and target are one shortcut shown in several places, one YAML item per place. */
interface Group {
  key: string;
  items: ShortcutItem[];
}
function groupShortcuts(list: ShortcutItem[]): Group[] {
  const groups = new Map<string, Group>();
  for (const sc of list) {
    const key = `${sc.name}\u0000${sc.target}`;
    const g = groups.get(key);
    if (g) g.items.push(sc);
    else groups.set(key, { key, items: [sc] });
  }
  return [...groups.values()];
}

interface Suggestion {
  name: string;
  target: string;
  icon?: string;
  file: string;
}
type Detect = { state: "idle" } | { state: "busy" } | { state: "none" } | { state: "unavailable" } | { state: "found"; suggestion: Suggestion };

const baseName = (p: string): string => p.split(/[\\/]/).pop() ?? p;

/** How the shortcut looks in the Start menu and on the desktop. */
function ShortcutPreview({ name, locs, icon }: { name: string; locs: Loc[]; icon?: string }) {
  const t = useT();
  const styles = useStyles();
  const image = useImage(icon);
  const word = (l: Loc) => (l === "desktop" ? t("shortcuts.onDesktop") : l === "startup" ? t("shortcuts.onStartup") : t("shortcuts.inStart"));
  const where = locs.map(word).join(", ");
  return (
    <div className={styles.preview} role="img" aria-label={t("shortcuts.previewLabel", { name: name || "?", where })}>
      {locs.map((l) => (
        <div key={l} className={styles.frame} aria-hidden="true">
          <p className={styles.cap}>{word(l)}</p>
          <div className={styles.tile}>
            <span className={styles.icon}>{image ? <img src={image} alt="" width={32} height={32} /> : <AppGeneric20Regular />}</span>
            <span>{name || "?"}</span>
          </div>
        </div>
      ))}
    </div>
  );
}

/** The two (or three) places a shortcut can go, as checkboxes. */
function LocationChecks({ checked, onChange, minOne }: { checked: Loc[]; onChange: (loc: Loc, on: boolean) => void; minOne: boolean }) {
  const t = useT();
  const styles = useStyles();
  const box = (loc: Loc, label: string) => (
    <Checkbox label={label} checked={checked.includes(loc)} disabled={minOne && checked.length === 1 && checked[0] === loc} onChange={(_, d) => onChange(loc, !!d.checked)} />
  );
  return (
    <div role="group" aria-label={t("shortcuts.where")}>
      <strong>{t("shortcuts.where")}</strong>
      <div className={styles.checks}>
        {box("desktop", t("shortcuts.onDesktopBox"))}
        {box("startMenu", t("shortcuts.inStartBox"))}
      </div>
    </div>
  );
}

/** A text field that edits one key on every entry of a group. */
function GroupText({ group, field, label, ltr, required, list, installedFile }: { group: Group; field: keyof ShortcutItem & string; label: string; ltr?: boolean; required?: boolean; list?: string; /** Offer the picker of the installed files. */ installedFile?: boolean }) {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const external = String(group.items[0]![field] ?? "");
  const [draft, setDraft] = useState(external);
  const dirty = useRef(false);
  useEffect(() => {
    if (!dirty.current || external === draft) {
      setDraft(external);
      dirty.current = false;
    }
  }, [external, draft]);
  const commit = (picked?: string) => {
    const v = (picked ?? draft).trim();
    if (v === external || (required && v === "")) return;
    const idx = group.items.map((i) => i.index);
    store.edit((d) =>
      composeEdits(d.text, idx.map((i) => (x) => (v === "" ? (x.has(["shortcuts", i, field]) ? x.remove(["shortcuts", i, field]) : []) : x.set(["shortcuts", i, field], v)))),
    );
  };
  const message = required && draft.trim() === "" ? t("issue.required", { key: label }) : undefined;
  return (
    <FieldRow path={["shortcuts", group.items[0]!.index, field]} label={label} helpKey={field === "name" || field === "target" ? (`help.shortcuts.${field}` as const) : undefined} required={required} message={message}>
      <Input
        value={draft}
        dir={ltr ? "ltr" : undefined}
        className={ltr ? styles.mono : undefined}
        list={list}
        onChange={(_, d) => {
          dirty.current = true;
          setDraft(d.value);
        }}
        onBlur={() => commit()}
        onKeyDown={(e) => e.key === "Enter" && commit()}
        contentAfter={
          installedFile ? (
            <InstalledFilePicker
              onPick={(p) => {
                dirty.current = true;
                setDraft(p);
                commit(p);
              }}
              trigger={<Button appearance="transparent" size="small" icon={<Folder16Regular />} aria-label={t("inputs.file.open")} />}
            />
          ) : undefined
        }
      />
    </FieldRow>
  );
}

/** 7.4 Shortcuts: one card per shortcut, with a checkbox pair for where it appears and a suggestion found from the files. */
export function ShortcutsScreen() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const list = s.project.shortcuts;
  const groups = groupShortcuts(list);
  const { files } = s.project;
  const productName = s.project.product.name;
  const targets = [...new Set(files.map((f) => f.source).filter((x) => x && !/[*?]/.test(x) && /\.[A-Za-z0-9]{1,6}$/.test(x)).map((x) => x.split(/[\\/]/).pop()!))];
  const [detect, setDetect] = useState<Detect>({ state: "idle" });
  const [sugLocs, setSugLocs] = useState<Loc[]>(["desktop", "startMenu"]);

  const item = (name: string, target: string, loc: Loc, extra: Partial<ShortcutItem> = {}) => {
    const o: Record<string, string> = { name, target, location: loc };
    for (const k of ["arguments", "description", "icon", "workingDirectory"] as const) if (extra[k]) o[k] = extra[k]!;
    return o;
  };
  /** Adds one entry per place, desktop and Start menu by default. */
  const create = (name: string, target: string, locs: Loc[], extra: Partial<ShortcutItem> = {}) =>
    store.edit((d) => composeEdits(d.text, locs.map((l) => (x) => x.insertItem(["shortcuts"], item(name, target, l, extra)))));
  const add = () => create(productName || t("shortcuts.newName"), targets[0] ?? "App.exe", ["desktop", "startMenu"]);

  const toggle = (g: Group, loc: Loc, on: boolean) => {
    const first = g.items[0]!;
    if (on) return store.edit((d) => d.insertItem(["shortcuts"], item(first.name, first.target, loc, first)));
    const victim = g.items.find((i) => locOf(i) === loc);
    if (victim) store.edit((d) => d.removeItem(["shortcuts"], victim.index));
  };
  const removeGroup = (g: Group) =>
    store.edit((d) => composeEdits(d.text, g.items.map((i) => i.index).sort((a, b) => b - a).map((i) => (x) => x.removeItem(["shortcuts"], i))));

  const run = async () => {
    setDetect({ state: "busy" });
    // A single .exe rule needs no scan: its file name is the program.
    const exeRule = files.find((f) => f.source && !/[*?]/.test(f.source) && /\.exe$/i.test(f.source));
    if (exeRule) {
      return setDetect({ state: "found", suggestion: { name: productName || baseName(exeRule.source).replace(/\.exe$/i, ""), target: joinPath(normTarget(exeRule.target), baseName(exeRule.source)), file: baseName(exeRule.source) } });
    }
    const rule = files.find((f) => f.source && !/[*?]/.test(f.source) && isFolderSource(f.source));
    if (!rule) return setDetect({ state: "none" });
    const scan = await scanFolder(store, rule.source);
    if (scan === "unavailable") return setDetect({ state: "unavailable" });
    const exe = scan?.executables[0];
    if (!scan || !exe) return setDetect({ state: "none" });
    const icon = exe.hasIcon ? exe.path : scan.icons[0];
    setDetect({
      state: "found",
      suggestion: {
        name: exe.productName || productName || baseName(exe.path).replace(/\.exe$/i, ""),
        target: joinPath(normTarget(rule.target), exe.path),
        icon: icon ? joinPath(rule.source, icon).replace(/^\.\//, "") : undefined,
        file: baseName(exe.path),
      },
    });
  };

  // With no shortcuts yet, look for the program to run once as soon as the files are known.
  const filesKey = files.map((f) => f.source).join("|");
  useEffect(() => {
    if (list.length === 0 && filesKey !== "") void run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [filesKey]);

  const sug = detect.state === "found" && !list.some((x) => x.target === detect.suggestion.target) ? detect.suggestion : undefined;

  return (
    <Screen title={t("shortcuts.title")} intro={t("shortcuts.intro")}>
      <Only keys={["shortcuts"]}>
        <Section title={t("shortcuts.sectionTitle")} description={t("shortcuts.how")}>
          <datalist id="shortcut-targets">{targets.map((x) => <option key={x} value={x} />)}</datalist>
          {detect.state !== "unavailable" && (
            <div className={styles.actions}>
              <Button icon={<Wand16Regular />} disabled={detect.state === "busy"} onClick={() => void run()}>
                {detect.state === "busy" ? t("shortcuts.detecting") : t("shortcuts.detect")}
              </Button>
            </div>
          )}
          <div aria-live="polite">
            {detect.state === "none" && <p className={styles.hint}>{t("shortcuts.detectNone")}</p>}
            {detect.state === "unavailable" && <p className={styles.hint}>{t("shortcuts.detectUnavailable")}</p>}
          </div>
          {sug && (
            <div className={styles.suggest} role="group" aria-label={t("shortcuts.suggestTitle")}>
              <strong>{t("shortcuts.suggestTitle")}</strong>
              <p className={styles.body}>{t("shortcuts.suggestBody", { file: sug.file, name: sug.name, icon: sug.icon ? t("shortcuts.suggestIcon") : "" })}</p>
              <LocationChecks checked={sugLocs} minOne onChange={(l, on) => setSugLocs((c) => (on ? [...c, l] : c.filter((x) => x !== l)))} />
              <div>
                <Button appearance="primary" icon={<Add16Regular />} disabled={sugLocs.length === 0} onClick={() => create(sug.name, sug.target, sugLocs, { icon: sug.icon ?? "" } as Partial<ShortcutItem>)}>
                  {t("shortcuts.create")}
                </Button>
              </div>
            </div>
          )}
          <ItemList label={t("shortcuts.title")} addLabel={list.length === 0 ? t("shortcuts.emptyAction") : t("shortcuts.add")} onAdd={add} empty={t("shortcuts.empty")}>
            {groups.map((g) => {
              const first = g.items[0]!;
              const locs = (["desktop", "startMenu", "startup"] as Loc[]).filter((l) => g.items.some((i) => locOf(i) === l));
              return (
                <ItemCard
                  key={g.key}
                  title={first.name || t("shortcuts.cardLabel", { n: first.index + 1 })}
                  summary={first.target}
                  collapsible={false}
                  actions={[{ id: "remove", label: t("shortcuts.remove"), icon: <Delete16Regular />, onClick: () => removeGroup(g) }]}
                >
                  <Grid>
                    <GroupText group={g} field="name" label={t("shortcuts.name")} required />
                    <GroupText group={g} field="target" label={t("shortcuts.target")} ltr required list="shortcut-targets" installedFile />
                  </Grid>
                  <LocationChecks checked={locs} minOne onChange={(l, on) => toggle(g, l, on)} />
                  <ShortcutPreview name={first.name} locs={locs} icon={first.icon} />
                  <Advanced>
                    <Grid>
                      <GroupText group={g} field="arguments" label={t("shortcuts.arguments")} ltr />
                      <GroupText group={g} field="icon" label={t("shortcuts.icon")} ltr />
                      <GroupText group={g} field="workingDirectory" label={t("shortcuts.workingDirectory")} ltr />
                      <GroupText group={g} field="description" label={t("shortcuts.description")} />
                    </Grid>
                    <Checkbox label={t("shortcuts.atStartupBox")} checked={locs.includes("startup")} disabled={locs.length === 1 && locs[0] === "startup"} onChange={(_, d) => toggle(g, "startup", !!d.checked)} />
                  </Advanced>
                </ItemCard>
              );
            })}
          </ItemList>
        </Section>
      </Only>
      <Only keys={["fileAssociations"]}><FileAssociationsSection /></Only>
      <Only keys={["protocols"]}><ProtocolsSection /></Only>
      <Only keys={["contextMenu"]}><ContextMenuSection /></Only>
    </Screen>
  );
}
