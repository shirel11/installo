// The "Appearance" section of the properties pane: the formatting keys of the selected element (`appearance:` of the contract), few controls at a time,
// grouped as Text, Box and Layout. Only the controls that apply to the kind of element are shown; a key that returns to its default is removed.
import { Button, Input, Slider, ToggleButton, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import {
  ArrowCounterclockwise16Regular,
  ChevronDown16Regular,
  ChevronRight16Regular,
  Dismiss16Regular,
  PaintBrush16Regular,
  TextAlignCenter16Regular,
  TextAlignLeft16Regular,
  TextAlignRight16Regular,
  TextItalic16Regular,
  TextUnderline16Regular,
} from "@fluentui/react-icons";
import { useEffect, useId, useState, type ReactElement } from "react";
import type { StringKey } from "../i18n";
import {
  ALIGNS,
  RANGES,
  THEME_COLORS,
  WEIGHTS,
  appearanceCount,
  appearanceOf,
  applicableTo,
  defaultSize,
  isHex,
  isThemeColor,
  type AppearanceKey,
} from "../screens/experience/appearance";
import { resetAppearance, setAppearance } from "../screens/experience/appearanceEdits";
import type { BlockNode } from "../screens/experience/blocks";
import { groupLookOf, setGroupLook } from "../screens/experience/groupLook";
import { useStore, useT } from "../state/context";
import { DEFAULT_ACCENT, LIGHT } from "./replica";
import { useController } from "./useController";

const useStyles = makeStyles({
  root: { display: "flex", flexDirection: "column", gap: "8px", minWidth: 0 },
  head: { justifyContent: "flex-start", paddingInline: "0", fontWeight: 600, color: tokens.colorNeutralForeground2 },
  body: { display: "flex", flexDirection: "column", gap: "12px", minWidth: 0 },
  group: { display: "flex", flexDirection: "column", gap: "8px", minWidth: 0 },
  sub: { margin: 0, fontSize: "12px", lineHeight: "16px", fontWeight: 600, color: tokens.colorNeutralForeground3 },
  note: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
  field: { display: "flex", flexDirection: "column", gap: "2px", minWidth: 0 },
  label: { fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
  grid: { display: "grid", gridTemplateColumns: "repeat(2, minmax(0, 1fr))", gap: "8px" },
  row: { display: "flex", gap: "4px", alignItems: "center", flexWrap: "wrap" },
  segment: { display: "flex", gap: "2px", minWidth: 0 },
  segmentItem: { flex: "1 1 0", minWidth: 0, paddingInline: "4px" },
  swatches: { display: "flex", gap: "4px", alignItems: "center", flexWrap: "wrap" },
  swatch: {
    width: "20px",
    height: "20px",
    minWidth: "20px",
    padding: 0,
    borderRadius: "50%",
    border: `1px solid ${tokens.colorNeutralStroke1}`,
    cursor: "pointer",
    ":focus-visible": { outline: `2px solid ${tokens.colorStrokeFocus2}`, outlineOffset: "2px" },
  },
  swatchOn: { outline: `2px solid ${tokens.colorBrandStroke1}`, outlineOffset: "1px" },
  custom: { display: "flex", gap: "6px", alignItems: "center" },
  picker: { width: "32px", height: "24px", padding: 0, border: `1px solid ${tokens.colorNeutralStroke1}`, borderRadius: tokens.borderRadiusSmall, backgroundColor: "transparent", cursor: "pointer" },
  hex: { flex: "1 1 auto", minWidth: 0, direction: "ltr" },
  slider: { display: "flex", alignItems: "center", gap: "8px" },
  sliderValue: { minWidth: "40px", textAlign: "end", fontSize: "12px", color: tokens.colorNeutralForeground2 },
});

/** Hex values of the theme names for the swatches (the light palette of the replica: a swatch is a picture, not a setting). */
const SWATCH: Record<(typeof THEME_COLORS)[number], string> = { accent: DEFAULT_ACCENT, text: LIGHT.text, dim: LIGHT.textDim, success: LIGHT.success, warning: LIGHT.warning, danger: LIGHT.error };

/** The panel remembers whether it was left open from one selection to the next. */
let remembered = false;

/** A button group where at most one button is pressed; pressing the pressed one takes the value away. */
function Segmented<T extends string>({ label, value, items, onChange }: { label: string; value: T | undefined; items: { value: T; label: string; icon?: ReactElement }[]; onChange: (v: T | undefined) => void }) {
  const styles = useStyles();
  return (
    <div className={styles.segment} role="group" aria-label={label}>
      {items.map((it) => (
        <ToggleButton key={it.value} className={styles.segmentItem} size="small" appearance="outline" icon={it.icon} checked={value === it.value} aria-label={it.label} title={it.label} data-appearance-option={it.value} onClick={() => onChange(value === it.value ? undefined : it.value)}>
          {it.icon ? null : it.label}
        </ToggleButton>
      ))}
    </div>
  );
}

/** An integer field with a stepper, an empty box means "not set" and the default is shown as the placeholder. */
function NumberField({ label, value, min, max, placeholder, onChange, name }: { label: string; value: number | undefined; min: number; max: number; placeholder?: string; onChange: (v: number | undefined) => void; name: string }) {
  const styles = useStyles();
  const id = useId();
  const external = value === undefined ? "" : String(value);
  const [draft, setDraft] = useState(external);
  useEffect(() => setDraft(external), [external]);
  const commit = () => {
    if (draft.trim() === "") return value === undefined ? undefined : onChange(undefined);
    const n = Math.min(max, Math.max(min, Math.round(Number(draft))));
    if (!Number.isFinite(n)) return setDraft(external);
    setDraft(String(n));
    if (n !== value) onChange(n);
  };
  return (
    <div className={styles.field}>
      <label className={styles.label} htmlFor={id}>
        {label}
      </label>
      <Input id={id} type="number" size="small" min={min} max={max} step={1} value={draft} placeholder={placeholder} data-appearance={name} onChange={(_, d) => setDraft(d.value)} onBlur={commit} onKeyDown={(e) => e.key === "Enter" && commit()} />
    </div>
  );
}

/** Theme swatches, "Custom" (a native color box and a hex box) and "Default". A theme name follows light / dark; a hex color is fixed. */
function ColorField({ label, value, onChange, name }: { label: string; value: string | undefined; onChange: (v: string | undefined) => void; name: string }) {
  const t = useT();
  const styles = useStyles();
  const hexId = useId();
  const custom = value !== undefined && isHex(value);
  const [open, setOpen] = useState(custom);
  const shown = custom ? value : "#000000";
  const [draft, setDraft] = useState(custom ? value : "");
  useEffect(() => setDraft(custom ? value : ""), [custom, value]);
  const commitHex = (raw: string) => {
    const v = (raw.startsWith("#") ? raw : `#${raw}`).toUpperCase();
    if (isHex(v)) {
      if (v !== value) onChange(v);
    } else setDraft(custom ? value : "");
  };
  return (
    <div className={styles.field} role="group" aria-label={label} data-appearance-color={name}>
      <span className={styles.label}>{label}</span>
      <div className={styles.swatches}>
        <Button size="small" appearance="subtle" icon={<Dismiss16Regular />} aria-pressed={value === undefined} data-color-option="default" onClick={() => onChange(undefined)}>
          {t("designer.appearance.color.default")}
        </Button>
        {THEME_COLORS.map((c) => (
          <button
            key={c}
            type="button"
            className={mergeClasses(styles.swatch, value === c && styles.swatchOn)}
            style={{ backgroundColor: SWATCH[c] }}
            aria-label={t(`designer.appearance.color.${c}` as StringKey)}
            title={t(`designer.appearance.color.${c}` as StringKey)}
            aria-pressed={value === c}
            data-color-option={c}
            onClick={() => onChange(c)}
          />
        ))}
        <Button size="small" appearance={custom || open ? "outline" : "subtle"} aria-pressed={custom} aria-expanded={open || custom} data-color-option="custom" onClick={() => setOpen(!open)}>
          {t("designer.appearance.color.custom")}
        </Button>
      </div>
      {(open || custom) && (
        <>
          <div className={styles.custom}>
            <input type="color" className={styles.picker} value={shown.toLowerCase()} aria-label={t("designer.appearance.color.pick")} data-color-native="" onChange={(e) => commitHex(e.target.value)} />
            <Input id={hexId} className={styles.hex} size="small" value={draft} placeholder="#RRGGBB" aria-label={t("designer.appearance.color.hex")} data-color-hex="" onChange={(_, d) => setDraft(d.value)} onBlur={() => draft !== "" && commitHex(draft)} onKeyDown={(e) => e.key === "Enter" && draft !== "" && commitHex(draft)} />
          </div>
          <p className={styles.note} data-color-fixed-hint="">
            {t("designer.appearance.color.fixedHint")}
          </p>
        </>
      )}
      {value !== undefined && !custom && !isThemeColor(value) && <p className={styles.note}>{value}</p>}
    </div>
  );
}

/** Appearance of the selected element. Renders nothing for an element that takes no appearance or is not written in the document yet. */
export function AppearancePanel({ node }: { node: BlockNode }) {
  const t = useT();
  const store = useStore();
  const ctl = useController();
  const styles = useStyles();
  const applies = applicableTo(node);
  const count = appearanceCount(node);
  // A group opens its look at once: it is what people look for when a group does not look like the rest of the screen.
  const [open, setOpen] = useState(remembered || count > 0 || node.kind === "group");
  if (!applies || node.dataPath === undefined || node.virtual) return null;
  const ap = appearanceOf(node);
  const toggle = () => {
    remembered = !open;
    setOpen(!open);
  };
  const set = (key: AppearanceKey, value: string | number | boolean | undefined) => {
    ctl.history.boundary();
    store.edit(setAppearance(node, key, value));
  };
  const has = (k: AppearanceKey) => applies.text.includes(k) || applies.box.includes(k) || applies.layout.includes(k);
  const title = count > 0 ? t("designer.appearance.titleN", { n: count }) : t("designer.appearance.title");
  const divider = node.kind === "divider";
  const textKeys = applies.text.filter((k) => !divider || k === "color");
  const showText = textKeys.length > 0;
  const showBox = applies.box.length > 0;
  // The image has its own "Align" in its Layout group.
  const layoutKeys = applies.layout.filter((k) => !(node.kind === "image" && k === "align"));
  const showLayout = layoutKeys.length > 0;
  const num = (key: "borderWidth" | "radius" | "padding" | "spaceBefore" | "spaceAfter") => (
    <NumberField key={key} name={key} label={t(`designer.appearance.${key}` as StringKey)} value={ap[key]} min={RANGES[key].min} max={RANGES[key].max} placeholder="0" onChange={(v) => set(key, v)} />
  );
  return (
    <section className={styles.root} aria-label={t("designer.appearance.title")} data-appearance-panel="">
      <Button className={styles.head} appearance="transparent" size="small" aria-expanded={open} icon={open ? <ChevronDown16Regular /> : <ChevronRight16Regular className="mirror" />} onClick={toggle} data-appearance-toggle="">
        <PaintBrush16Regular />
        &nbsp;{title}
      </Button>
      {open && (
        <div className={styles.body}>
          {node.kind === "group" && (
            <div className={styles.group} role="group" aria-label={t("designer.group.look")} data-group-look="">
              <h5 className={styles.sub}>{t("designer.group.look")}</h5>
              <Segmented
                label={t("designer.group.look")}
                value={groupLookOf(node) === "custom" ? undefined : (groupLookOf(node) as "card" | "plain")}
                items={[
                  { value: "card", label: t("designer.group.look.card") },
                  { value: "plain", label: t("designer.group.look.plain") },
                ]}
                onChange={(v) => {
                  // Pressing the pressed one would take its value away: a group always has one of the two looks.
                  const next = v ?? (groupLookOf(node) === "plain" ? "plain" : "card");
                  if (next === groupLookOf(node)) return;
                  ctl.history.boundary();
                  store.edit(setGroupLook(node, next));
                  ctl.announce(t(next === "plain" ? "designer.group.announce.plain" : "designer.group.announce.card"));
                }}
              />
              <p className={styles.note}>{groupLookOf(node) === "custom" ? t("designer.group.look.customNote") : t("designer.group.look.note")}</p>
            </div>
          )}
          {showText && (
            <div className={styles.group} role="group" aria-label={t("designer.appearance.text")}>
              <h5 className={styles.sub}>{divider ? t("designer.appearance.line") : t("designer.appearance.text")}</h5>
              {has("size") && <NumberField name="size" label={t("designer.appearance.size")} value={ap.size} min={RANGES.size.min} max={RANGES.size.max} placeholder={String(defaultSize(node))} onChange={(v) => set("size", v)} />}
              {has("weight") && (
                <div className={styles.field}>
                  <span className={styles.label}>{t("designer.appearance.weight")}</span>
                  <Segmented label={t("designer.appearance.weight")} value={ap.weight} items={WEIGHTS.map((w) => ({ value: w, label: t(`designer.appearance.weight.${w}` as StringKey) }))} onChange={(v) => set("weight", v)} />
                </div>
              )}
              {has("italic") && (
                <div className={styles.row}>
                  <ToggleButton size="small" appearance="outline" icon={<TextItalic16Regular />} checked={ap.italic === true} data-appearance="italic" onClick={() => set("italic", ap.italic ? undefined : true)}>
                    {t("designer.appearance.italic")}
                  </ToggleButton>
                  <ToggleButton size="small" appearance="outline" icon={<TextUnderline16Regular />} checked={ap.underline === true} data-appearance="underline" onClick={() => set("underline", ap.underline ? undefined : true)}>
                    {t("designer.appearance.underline")}
                  </ToggleButton>
                </div>
              )}
              {has("color") && <ColorField name="color" label={divider ? t("designer.appearance.line") : t("designer.appearance.color")} value={ap.color} onChange={(v) => set("color", v)} />}
            </div>
          )}
          {showBox && (
            <div className={styles.group} role="group" aria-label={t("designer.appearance.box")}>
              <h5 className={styles.sub}>{t("designer.appearance.box")}</h5>
              {has("background") && <ColorField name="background" label={t("designer.appearance.background")} value={ap.background} onChange={(v) => set("background", v)} />}
              {has("border") && <ColorField name="border" label={t("designer.appearance.border")} value={ap.border} onChange={(v) => set("border", v)} />}
              <div className={styles.grid}>{(["borderWidth", "radius", "padding"] as const).filter(has).map(num)}</div>
            </div>
          )}
          {showLayout && (
            <div className={styles.group} role="group" aria-label={t("designer.appearance.layout")}>
              <h5 className={styles.sub}>{t("designer.appearance.layout")}</h5>
              {layoutKeys.includes("align") && (
                <div className={styles.field}>
                  <span className={styles.label}>{t("designer.appearance.align")}</span>
                  <Segmented
                    label={t("designer.appearance.align")}
                    value={ap.align}
                    items={ALIGNS.map((a) => ({
                      value: a,
                      label: t(`designer.appearance.align.${a}` as StringKey),
                      // `start` and `end` follow the reading direction, so their icons turn around in a right to left Studio.
                      icon: a === "center" ? <TextAlignCenter16Regular /> : a === "start" ? <TextAlignLeft16Regular className="mirror" /> : <TextAlignRight16Regular className="mirror" />,
                    }))}
                    onChange={(v) => set("align", v)}
                  />
                </div>
              )}
              {layoutKeys.includes("width") && (
                <div className={styles.field}>
                  <span className={styles.label}>{t("designer.appearance.width")}</span>
                  <div className={styles.slider} onPointerDownCapture={() => ctl.history.boundary()} onKeyDownCapture={() => ctl.history.boundary()}>
                    <Slider
                      style={{ flex: "1 1 auto", minWidth: 0 }}
                      min={RANGES.width.min}
                      max={RANGES.width.max}
                      step={5}
                      value={ap.width ?? RANGES.width.max}
                      aria-label={t("designer.appearance.width")}
                      data-appearance="width"
                      onChange={(_, d) => {
                        const v = d.value;
                        // Full width is the default: it is not written.
                        const next = v >= RANGES.width.max ? undefined : v;
                        if (next !== ap.width) store.edit(setAppearance(node, "width", next));
                      }}
                    />
                    <span className={styles.sliderValue} data-appearance-width-value="">
                      {ap.width === undefined ? t("designer.appearance.widthFull") : `${ap.width}%`}
                    </span>
                  </div>
                </div>
              )}
              <div className={styles.grid}>{(["spaceBefore", "spaceAfter"] as const).filter((k) => layoutKeys.includes(k)).map(num)}</div>
            </div>
          )}
          {count > 0 && (
            <div className={styles.row}>
              <Button
                size="small"
                appearance="outline"
                icon={<ArrowCounterclockwise16Regular />}
                data-appearance-reset=""
                onClick={() => {
                  ctl.history.boundary();
                  store.edit(resetAppearance(node));
                  ctl.announce(t("designer.appearance.announce.reset"));
                }}
              >
                {t("designer.appearance.reset")}
              </Button>
            </div>
          )}
        </div>
      )}
    </section>
  );
}
