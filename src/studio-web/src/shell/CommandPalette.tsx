import { Dialog, DialogBody, DialogContent, DialogSurface, DialogTitle, Input, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { useEffect, useMemo, useState } from "react";
import { topicOfPath } from "../doc/model";
import { useStore, useStudio, useT } from "../state/context";
import { buildCommands } from "./commands";
import { searchModel } from "./search";

const useStyles = makeStyles({
  surface: { maxWidth: "560px", width: "90vw", alignSelf: "flex-start", marginBlockStart: "10vh" },
  list: { listStyle: "none", margin: `${tokens.spacingVerticalS} 0 0`, padding: 0, maxHeight: "50vh", overflowY: "auto" },
  option: { padding: `${tokens.spacingVerticalS} ${tokens.spacingHorizontalM}`, cursor: "pointer", display: "flex", gap: tokens.spacingHorizontalM, borderRadius: tokens.borderRadiusMedium },
  active: { backgroundColor: tokens.colorSubtleBackgroundSelected, outline: `1px solid ${tokens.colorNeutralStroke1}` },
  group: { color: tokens.colorNeutralForeground2, fontSize: tokens.fontSizeBase200, padding: `${tokens.spacingVerticalS} ${tokens.spacingHorizontalM} 0` },
  hint: { color: tokens.colorNeutralForeground2, marginInlineStart: "auto" },
});

interface Item {
  id: string;
  title: string;
  hint?: string;
  run: () => void;
}

/** Ctrl+K / Ctrl+Shift+P: every screen, every action, and a search over the project model. */
export function CommandPalette() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const [query, setQuery] = useState("");
  const [active, setActive] = useState(0);

  useEffect(() => {
    if (s.paletteOpen) {
      setQuery("");
      setActive(0);
    }
  }, [s.paletteOpen]);

  const { commands, hits } = useMemo(() => {
    const q = query.trim().toLowerCase();
    const all = buildCommands(store, s, t);
    const commands: Item[] = all
      .filter((c) => q === "" || (c.title + " " + (c.keywords ?? "")).toLowerCase().includes(q))
      .map((c) => ({ id: c.id, title: c.title, run: c.run }));
    const hits: Item[] = searchModel(s.project.raw, q).map((h, i) => ({
      id: `hit.${i}`,
      title: h.label,
      hint: h.text.length > 40 ? h.text.slice(0, 40) + "..." : h.text,
      run: () => store.navigate(topicOfPath(h.path), h.path),
    }));
    return { commands, hits };
  }, [query, s, store, t]);

  const items = [...commands, ...hits];
  const act = Math.min(active, Math.max(0, items.length - 1));
  const run = (it: Item | undefined) => {
    if (!it) return;
    store.setPalette(false);
    it.run();
  };

  return (
    <Dialog open={s.paletteOpen} onOpenChange={(_, d) => store.setPalette(d.open)}>
      <DialogSurface className={styles.surface} aria-label={t("palette.title")}>
        <DialogBody>
          <DialogTitle>{t("palette.title")}</DialogTitle>
          <DialogContent>
            <Input
              autoFocus
              value={query}
              placeholder={t("palette.placeholder")}
              role="combobox"
              aria-expanded="true"
              aria-controls="palette-list"
              aria-autocomplete="list"
              aria-activedescendant={items[act] ? `palette-${items[act]!.id}` : undefined}
              aria-label={t("palette.placeholder")}
              onChange={(_, d) => { setQuery(d.value); setActive(0); }}
              onKeyDown={(e) => {
                if (e.key === "ArrowDown") { e.preventDefault(); setActive(Math.min(items.length - 1, act + 1)); }
                else if (e.key === "ArrowUp") { e.preventDefault(); setActive(Math.max(0, act - 1)); }
                else if (e.key === "Enter") { e.preventDefault(); run(items[act]); }
              }}
              style={{ width: "100%" }}
            />
            <ul id="palette-list" role="listbox" aria-label={t("palette.results")} className={styles.list}>
              {items.map((it, i) => (
                <li key={it.id} id={`palette-${it.id}`} role="option" aria-selected={i === act} className={mergeClasses(styles.option, i === act && styles.active)} onMouseMove={() => setActive(i)} onClick={() => run(it)}>
                  <span>{it.title}</span>
                  {it.hint && <span className={mergeClasses(styles.hint, "ltr")}>{it.hint}</span>}
                </li>
              ))}
              {items.length === 0 && <li role="option" aria-selected="false" aria-disabled="true" className={styles.option}>{t("palette.none")}</li>}
            </ul>
          </DialogContent>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}
