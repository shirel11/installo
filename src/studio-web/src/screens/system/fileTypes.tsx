import { Advanced, Grid } from "../../components/layout";
import { TextField } from "../../components/fields";
import { useT } from "../../state/context";
import { FeatureSelect } from "../content/FeatureSelect";
import { BoolField, ChoiceChecksField, ListSection, ListTextField, NumberField, text, useItems, useSystemStyles } from "./parts";

const RESERVED_SCHEMES = ["http", "https", "file", "mailto"];

const joined = (v: unknown): string => (Array.isArray(v) ? v.map(text).join(", ") : text(v));

/** The icon, icon number and feature keys that file types, protocols and menu entries share. */
function IconKeys({ base, ns }: { base: Array<string | number>; ns: "fileAssociations" | "protocols" | "contextMenu" }) {
  const t = useT();
  return (
    <>
      <TextField path={[...base, "icon"]} label={t("ext.icon")} helpKey={`help.${ns}.icon` as const} ltr />
      <NumberField path={[...base, "iconIndex"]} label={t("ext.iconIndex")} helpKey={`help.${ns}.iconIndex` as const} min={0} max={65535} invalidText={t("ext.iconIndexInvalid")} />
      <FeatureSelect path={[...base, "feature"]} label={t("ext.feature")} />
    </>
  );
}

/** File types: which program opens which extensions. The rare keys, including extra actions, are under Advanced. */
export function FileAssociationsSection() {
  const t = useT();
  const open = useItems("fileAssociations").length > 0;
  return (
    <Advanced title={t("fa.section")} forceOpen={open}>
      <ListSection
        section="fileAssociations"
        title={t("fa.section")}
        emptyText={t("fa.empty")}
        addLabel={t("fa.add")}
        newItem={() => ({ extensions: "", description: "", program: "" })}
        cardTitle={(it, i) => joined(it.extensions) || t("fa.card", { n: i + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(_, i) => (
          <>
            <Grid>
              <ListTextField
                path={["fileAssociations", i, "extensions"]}
                label={t("fa.extensions")}
                helpKey="help.fileAssociations.extensions"
                hint={t("fa.extensionsHint")}
                ltr
                required
                placeholder=".acme, .acmex"
                validate={(items) => {
                  const bad = items.find((x) => !x.startsWith("."));
                  return bad ? t("fa.extensionsInvalid", { name: bad }) : undefined;
                }}
              />
              <TextField path={["fileAssociations", i, "description"]} label={t("fa.description")} helpKey="help.fileAssociations.description" required placeholder="Acme document" />
              <TextField path={["fileAssociations", i, "program"]} label={t("fa.program")} helpKey="help.fileAssociations.program" ltr required placeholder="Acme.exe" />
            </Grid>
            <Advanced>
              <Grid>
                <TextField path={["fileAssociations", i, "progId"]} label={t("fa.progId")} helpKey="help.fileAssociations.progId" ltr placeholder="Acme.Document" />
                <TextField path={["fileAssociations", i, "arguments"]} label={t("ext.arguments")} helpKey="help.fileAssociations.arguments" ltr placeholder={'"%1"'} />
                <TextField path={["fileAssociations", i, "contentType"]} label={t("fa.contentType")} helpKey="help.fileAssociations.contentType" ltr placeholder="application/x-acme" />
                <IconKeys base={["fileAssociations", i]} ns="fileAssociations" />
              </Grid>
              <BoolField path={["fileAssociations", i, "setAsDefault"]} label={t("fa.setAsDefault")} helpKey="help.fileAssociations.setAsDefault" />
              <ListSection
                inline
                section="verbs"
                path={["fileAssociations", i, "verbs"]}
                title={t("fa.verbs")}
                emptyText={t("fa.verbsEmpty")}
                addLabel={t("fa.verbAdd")}
                newItem={() => ({ name: "print" })}
                cardTitle={(v, n) => text(v.name) || t("fa.verbCard", { n: n + 1 })}
                removeLabel={(name) => t("system.remove", { name })}
              >
                {(_, n) => (
                  <Grid>
                    <TextField path={["fileAssociations", i, "verbs", n, "name"]} label={t("fa.verbName")} helpKey="help.fileAssociations.verbName" ltr required />
                    <TextField path={["fileAssociations", i, "verbs", n, "label"]} label={t("fa.verbLabel")} helpKey="help.fileAssociations.verbLabel" placeholder="&Print" />
                    <TextField path={["fileAssociations", i, "verbs", n, "arguments"]} label={t("ext.arguments")} helpKey="help.fileAssociations.verbArguments" ltr />
                  </Grid>
                )}
              </ListSection>
            </Advanced>
          </>
        )}
      </ListSection>
    </Advanced>
  );
}

/** URL protocol handlers such as acme://. */
export function ProtocolsSection() {
  const t = useT();
  const sys = useSystemStyles();
  const open = useItems("protocols").length > 0;
  return (
    <Advanced title={t("proto.section")} forceOpen={open}>
      <ListSection
        section="protocols"
        title={t("proto.section")}
        emptyText={t("proto.empty")}
        addLabel={t("proto.add")}
        newItem={() => ({ scheme: "", program: "" })}
        cardTitle={(it, i) => (text(it.scheme) ? `${text(it.scheme)}://` : t("proto.card", { n: i + 1 }))}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(it, i) => (
          <>
            <Grid>
              <TextField path={["protocols", i, "scheme"]} label={t("proto.scheme")} helpKey="help.protocols.scheme" hint={t("proto.schemeHint")} ltr required placeholder="acme" />
              <TextField path={["protocols", i, "program"]} label={t("proto.program")} helpKey="help.protocols.program" ltr required placeholder="Acme.exe" />
            </Grid>
            {RESERVED_SCHEMES.includes(text(it.scheme).toLowerCase()) && <p className={sys.warn} role="status">{t("proto.reserved", { name: text(it.scheme) })}</p>}
            <Advanced>
              <Grid>
                <TextField path={["protocols", i, "description"]} label={t("proto.description")} helpKey="help.protocols.description" />
                <TextField path={["protocols", i, "arguments"]} label={t("ext.arguments")} helpKey="help.protocols.arguments" ltr placeholder={'"%1"'} />
                <IconKeys base={["protocols", i]} ns="protocols" />
              </Grid>
            </Advanced>
          </>
        )}
      </ListSection>
    </Advanced>
  );
}

/** Classic right-click menu entries. */
export function ContextMenuSection() {
  const t = useT();
  const sys = useSystemStyles();
  const open = useItems("contextMenu").length > 0;
  return (
    <Advanced title={t("ctx.section")} forceOpen={open}>
      <ListSection
        section="contextMenu"
        title={t("ctx.section")}
        note={t("ctx.note")}
        emptyText={t("ctx.empty")}
        addLabel={t("ctx.add")}
        newItem={() => ({ name: "", program: "", on: "allFiles" })}
        cardTitle={(it, i) => text(it.name) || t("ctx.card", { n: i + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(it, i) => (
          <>
            <Grid>
              <TextField path={["contextMenu", i, "name"]} label={t("ctx.name")} helpKey="help.contextMenu.name" required />
              <TextField path={["contextMenu", i, "program"]} label={t("ctx.program")} helpKey="help.contextMenu.program" ltr required placeholder="Acme.exe" />
              <ListTextField path={["contextMenu", i, "extensions"]} label={t("ctx.extensions")} helpKey="help.contextMenu.extensions" hint={t("fa.extensionsHint")} ltr placeholder=".txt, .log" validate={(items) => {
                const bad = items.find((x) => !x.startsWith("."));
                return bad ? t("fa.extensionsInvalid", { name: bad }) : undefined;
              }} />
            </Grid>
            <ChoiceChecksField
              path={["contextMenu", i, "on"]}
              label={t("ctx.on")}
              helpKey="help.contextMenu.on"
              options={[
                { value: "allFiles", label: t("ctx.onAllFiles") },
                { value: "folders", label: t("ctx.onFolders") },
                { value: "background", label: t("ctx.onBackground") },
              ]}
            />
            {!("on" in it) && !("extensions" in it) && <p className={sys.warn} role="status">{t("ctx.needsTarget")}</p>}
            <Advanced>
              <Grid>
                <TextField path={["contextMenu", i, "id"]} label={t("ctx.id")} helpKey="help.contextMenu.id" ltr />
                <TextField path={["contextMenu", i, "arguments"]} label={t("ext.arguments")} helpKey="help.contextMenu.arguments" ltr placeholder={'"%1"'} />
                <IconKeys base={["contextMenu", i]} ns="contextMenu" />
              </Grid>
            </Advanced>
          </>
        )}
      </ListSection>
    </Advanced>
  );
}
