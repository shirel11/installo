import { Advanced, Grid } from "../../components/layout";
import { SelectField, TextField } from "../../components/fields";
import { useT } from "../../state/context";
import type { PathSegment } from "../../doc/yamlDoc";
import { BoolField, GuidField, ListSection, ListTextField, NumberField, NumberOrPropertyField, PasswordPropertyField, TriStateField, text, useItemsAt, useSystemStyles } from "./parts";

const POOL_IDENTITIES = ["ApplicationPoolIdentity", "LocalService", "NetworkService", "LocalSystem"];
const POOL_PASSWORD = /^[A-Z_][A-Z0-9_.]*$/;
const RECYCLE_TIME = /^([01][0-9]|2[0-3]):[0-5][0-9]$/;

/** An identity written as DOMAIN\user, .\user or user@domain needs a password property. */
const isAccount = (identity: string): boolean => identity !== "" && !POOL_IDENTITIES.includes(identity) && /[\\@]/.test(identity);

/** The binding text, for example http://*:80. */
function bindingTitle(b: Record<string, unknown>): string {
  const protocol = text(b.protocol) || "http";
  const port = text(b.port) || (protocol === "https" ? "443" : "80");
  return `${protocol}://${text(b.host) || text(b.ip) || "*"}:${port}`;
}

const existingOptions = (t: ReturnType<typeof useT>) => [
  { value: "fail", label: t("iis.existingFail") },
  { value: "reuse", label: t("iis.existingReuse") },
];

const MAX_LIMIT = 4294967295;
const WEB_KEYS = ["authentication", "defaultDocuments", "compression", "requestLimits", "handlers", "modules", "rewriteRules"];
/** True when a site or an application already has one of the shared web settings (its "More options" then opens). */
const hasWebSettings = (it: Record<string, unknown>): boolean => WEB_KEYS.some((k) => it[k] !== undefined);

/**
 * The settings a site and an application share: authentication, default documents, compression, request limits,
 * handler mappings, managed modules and URL Rewrite rules. `base` is the path of the site or the application.
 */
function WebSettings({ base, item }: { base: PathSegment[]; item: Record<string, unknown> }) {
  const t = useT();
  const sys = useSystemStyles();
  const tri = [
    { value: "", label: t("iisx.default") },
    { value: "true", label: t("iisx.on") },
    { value: "false", label: t("iisx.off") },
  ];
  const rules = Array.isArray(item.rewriteRules) ? item.rewriteRules : [];
  return (
    <>
      <div role="group" aria-label={t("iisx.auth")}>
        <Grid>
          <TriStateField path={[...base, "authentication", "anonymous"]} label={t("iisx.anonymous")} helpKey="help.iis.auth.anonymous" options={tri} />
          <TriStateField path={[...base, "authentication", "windows"]} label={t("iisx.windows")} helpKey="help.iis.auth.windows" options={tri} />
          <TriStateField path={[...base, "authentication", "basic"]} label={t("iisx.basic")} helpKey="help.iis.auth.basic" options={tri} />
        </Grid>
      </div>
      <Grid>
        <TriStateField path={[...base, "compression", "static"]} label={t("iisx.compressionStatic")} helpKey="help.iis.compression.static" options={tri} />
        <TriStateField path={[...base, "compression", "dynamic"]} label={t("iisx.compressionDynamic")} helpKey="help.iis.compression.dynamic" options={tri} />
        <ListTextField path={[...base, "defaultDocuments"]} label={t("iisx.defaultDocuments")} helpKey="help.iis.defaultDocuments" hint={t("iisx.defaultDocumentsHint")} ltr alwaysList placeholder="index.html" />
        <NumberField path={[...base, "requestLimits", "maxAllowedContentLength"]} label={t("iisx.maxContent")} helpKey="help.iis.limits.maxAllowedContentLength" min={1} max={MAX_LIMIT} invalidText={t("iisx.limitInvalid")} />
        <NumberField path={[...base, "requestLimits", "maxUrl"]} label={t("iisx.maxUrl")} helpKey="help.iis.limits.maxUrl" min={1} max={MAX_LIMIT} invalidText={t("iisx.limitInvalid")} />
        <NumberField path={[...base, "requestLimits", "maxQueryString"]} label={t("iisx.maxQuery")} helpKey="help.iis.limits.maxQueryString" min={1} max={MAX_LIMIT} invalidText={t("iisx.limitInvalid")} />
      </Grid>

      <ListSection
        inline
        section="handlers"
        path={[...base, "handlers"]}
        title={t("iisx.handlers")}
        emptyText={t("iisx.handlersEmpty")}
        addLabel={t("iisx.handlerAdd")}
        newItem={() => ({ name: "", path: "" })}
        cardTitle={(h, n) => text(h.name) || t("iisx.handlerCard", { n: n + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(_, n) => {
          const hp = [...base, "handlers", n];
          return (
            <Grid>
              <TextField path={[...hp, "name"]} label={t("iisx.name")} helpKey="help.iis.handler.name" ltr required placeholder="AcmeHandler" />
              <TextField path={[...hp, "path"]} label={t("iisx.hPath")} helpKey="help.iis.handler.path" ltr required placeholder="*.acme" />
              <TextField path={[...hp, "verb"]} label={t("iisx.hVerb")} helpKey="help.iis.handler.verb" ltr placeholder="*" />
              <TextField path={[...hp, "type"]} label={t("iisx.hType")} helpKey="help.iis.handler.type" ltr placeholder="Acme.Handler, Acme" />
              <TextField path={[...hp, "modules"]} label={t("iisx.hModules")} helpKey="help.iis.handler.modules" ltr placeholder="FastCgiModule" />
              <TextField path={[...hp, "scriptProcessor"]} label={t("iisx.hScriptProcessor")} helpKey="help.iis.handler.scriptProcessor" ltr />
              <SelectField
                path={[...hp, "resourceType"]}
                label={t("iisx.hResourceType")}
                helpKey="help.iis.handler.resourceType"
                options={[
                  { value: "unspecified", label: t("iisx.rtUnspecified") },
                  { value: "file", label: t("iisx.rtFile") },
                  { value: "directory", label: t("iisx.rtDirectory") },
                  { value: "either", label: t("iisx.rtEither") },
                ]}
              />
              <TextField path={[...hp, "preCondition"]} label={t("iisx.preCondition")} helpKey="help.iis.handler.preCondition" ltr placeholder="integratedMode" />
            </Grid>
          );
        }}
      </ListSection>

      <ListSection
        inline
        section="modules"
        path={[...base, "modules"]}
        title={t("iisx.modules")}
        emptyText={t("iisx.modulesEmpty")}
        addLabel={t("iisx.moduleAdd")}
        newItem={() => ({ name: "", type: "" })}
        cardTitle={(m, n) => text(m.name) || t("iisx.moduleCard", { n: n + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(_, n) => {
          const mp = [...base, "modules", n];
          return (
            <Grid>
              <TextField path={[...mp, "name"]} label={t("iisx.name")} helpKey="help.iis.module.name" ltr required placeholder="AcmeAudit" />
              <TextField path={[...mp, "type"]} label={t("iisx.mType")} helpKey="help.iis.module.type" ltr required placeholder="Acme.Audit, Acme" />
              <TextField path={[...mp, "preCondition"]} label={t("iisx.preCondition")} helpKey="help.iis.module.preCondition" ltr placeholder="managedHandler" />
            </Grid>
          );
        }}
      </ListSection>

      <ListSection
        inline
        section="rewriteRules"
        path={[...base, "rewriteRules"]}
        title={t("iisx.rules")}
        emptyText={t("iisx.rulesEmpty")}
        addLabel={t("iisx.ruleAdd")}
        newItem={() => ({ name: "", url: "(.*)", to: "" })}
        cardTitle={(r, n) => text(r.name) || t("iisx.ruleCard", { n: n + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(r, n) => {
          const rp = [...base, "rewriteRules", n];
          const action = text(r.action) || "rewrite";
          return (
            <>
              <Grid>
                <TextField path={[...rp, "name"]} label={t("iisx.name")} helpKey="help.iis.rule.name" ltr required placeholder="ForceHttps" />
                <TextField path={[...rp, "url"]} label={t("iisx.rUrl")} helpKey="help.iis.rule.url" ltr required placeholder="(.*)" />
                <SelectField
                  path={[...rp, "action"]}
                  label={t("iisx.rAction")}
                  helpKey="help.iis.rule.action"
                  emptyLabel={t("iisx.actRewrite")}
                  options={[
                    { value: "redirect", label: t("iisx.actRedirect") },
                    { value: "abortRequest", label: t("iisx.actAbort") },
                  ]}
                />
                {(action !== "abortRequest" || r.to !== undefined) && <TextField path={[...rp, "to"]} label={t("iisx.rTo")} helpKey="help.iis.rule.to" ltr required placeholder="https://{HTTP_HOST}/{R:1}" />}
                {(action === "redirect" || r.redirectType !== undefined) && (
                  <SelectField
                    path={[...rp, "redirectType"]}
                    label={t("iisx.rRedirectType")}
                    helpKey="help.iis.rule.redirectType"
                    emptyLabel={t("iisx.redirPermanent")}
                    options={[
                      { value: "found", label: t("iisx.redirFound") },
                      { value: "seeOther", label: t("iisx.redirSeeOther") },
                      { value: "temporary", label: t("iisx.redirTemporary") },
                    ]}
                  />
                )}
              </Grid>
              <BoolField path={[...rp, "ignoreCase"]} label={t("iisx.rIgnoreCase")} helpKey="help.iis.rule.ignoreCase" defaultValue />
              <BoolField path={[...rp, "appendQueryString"]} label={t("iisx.rAppendQuery")} helpKey="help.iis.rule.appendQueryString" defaultValue />
              <BoolField path={[...rp, "stopProcessing"]} label={t("iisx.rStop")} helpKey="help.iis.rule.stopProcessing" />
              <ListSection
                inline
                section="conditions"
                path={[...rp, "conditions"]}
                title={t("iisx.conditions")}
                emptyText={t("iisx.condEmpty")}
                addLabel={t("iisx.condAdd")}
                newItem={() => ({ input: "", pattern: "" })}
                cardTitle={(c, k) => text(c.input) || t("iisx.condCard", { n: k + 1 })}
                removeLabel={(name) => t("system.remove", { name })}
              >
                {(_, k) => {
                  const cp = [...rp, "conditions", k];
                  return (
                    <>
                      <Grid>
                        <TextField path={[...cp, "input"]} label={t("iisx.cInput")} helpKey="help.iis.condition.input" ltr required placeholder="{HTTPS}" />
                        <TextField path={[...cp, "pattern"]} label={t("iisx.cPattern")} helpKey="help.iis.condition.pattern" ltr required placeholder="^OFF$" />
                      </Grid>
                      <BoolField path={[...cp, "negate"]} label={t("iisx.cNegate")} helpKey="help.iis.condition.negate" />
                    </>
                  );
                }}
              </ListSection>
            </>
          );
        }}
      </ListSection>
      {rules.length > 0 && <p className={sys.note}>{t("iisx.rulesNote")}</p>}
    </>
  );
}

/** IIS: application pools, new sites with their bindings, and applications below a site. */
export function IisSection() {
  const t = useT();
  const sys = useSystemStyles();
  const pools = useItemsAt(["iis", "appPools"]);
  const sites = useItemsAt(["iis", "sites"]);
  const apps = useItemsAt(["iis", "applications"]);
  const open = pools.length + sites.length + apps.length > 0;
  const siteNames = sites.map((s) => text(s.name)).filter((x) => x !== "");
  const poolNames = pools.map((p) => text(p.name)).filter((x) => x !== "");
  const existing = existingOptions(t);
  return (
    <Advanced title={t("iis.section")} forceOpen={open}>
      <p className={sys.note}>{t("iis.intro")}</p>
      <datalist id="iis-pools">{poolNames.map((n) => <option key={n} value={n} />)}</datalist>
      <datalist id="iis-sites">{["Default Web Site", ...siteNames].map((n) => <option key={n} value={n} />)}</datalist>
      <datalist id="iis-identities">{POOL_IDENTITIES.map((n) => <option key={n} value={n} />)}</datalist>

      <ListSection
        section="appPools"
        path={["iis", "appPools"]}
        title={t("pool.section")}
        emptyText={t("pool.empty")}
        addLabel={t("pool.add")}
        newItem={() => ({ name: "" })}
        cardTitle={(it, i) => text(it.name) || t("pool.card", { n: i + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(it, i) => {
          const base = ["iis", "appPools", i];
          const identity = text(it.identity);
          return (
            <>
              <Grid>
                <TextField path={[...base, "name"]} label={t("pool.name")} helpKey="help.iis.pool.name" ltr required placeholder="AcmePool" />
                <SelectField
                  path={[...base, "managedRuntime"]}
                  label={t("pool.runtime")}
                  helpKey="help.iis.pool.managedRuntime"
                  emptyLabel={t("pool.runtimeNone")}
                  options={[{ value: "v4.0", label: t("pool.runtimeV4") }]}
                />
                <TextField path={[...base, "identity"]} label={t("pool.identity")} helpKey="help.iis.pool.identity" ltr list="iis-identities" placeholder="ApplicationPoolIdentity" />
              </Grid>
              {identity === "LocalSystem" && <p className={sys.warn} role="status">{t("pool.localSystem")}</p>}
              {isAccount(identity) && (
                <Grid>
                  <PasswordPropertyField path={[...base, "password"]} label={t("pool.password")} helpKey="help.iis.pool.password" pattern={POOL_PASSWORD} placeholder="POOL_PASSWORD" invalidText={t("pool.passwordInvalid")} />
                </Grid>
              )}
              <Advanced>
                <Grid>
                  <SelectField
                    path={[...base, "pipeline"]}
                    label={t("pool.pipeline")}
                    helpKey="help.iis.pool.pipeline"
                    emptyLabel={t("pool.pipelineIntegrated")}
                    options={[{ value: "classic", label: t("pool.pipelineClassic") }]}
                  />
                  <SelectField
                    path={[...base, "startMode"]}
                    label={t("pool.startMode")}
                    helpKey="help.iis.pool.startMode"
                    emptyLabel={t("pool.startOnDemand")}
                    options={[{ value: "alwaysRunning", label: t("pool.startAlways") }]}
                  />
                  <NumberField path={[...base, "idleTimeoutMinutes"]} label={t("pool.idle")} helpKey="help.iis.pool.idleTimeoutMinutes" hint={t("pool.idleHint")} min={0} max={43200} invalidText={t("pool.idleInvalid")} />
                  <NumberField path={[...base, "recycleMinutes"]} label={t("pool.recycle")} helpKey="help.iis.pool.recycleMinutes" hint={t("pool.recycleHint")} min={0} max={525600} invalidText={t("pool.recycleInvalid")} />
                  <ListTextField
                    path={[...base, "recycleAt"]}
                    label={t("pool.recycleAt")}
                    helpKey="help.iis.pool.recycleAt"
                    hint={t("pool.recycleAtHint")}
                    ltr
                    alwaysList
                    placeholder="03:00"
                    validate={(items) => {
                      const bad = items.find((x) => !RECYCLE_TIME.test(x));
                      return bad ? t("pool.recycleAtInvalid", { name: bad }) : undefined;
                    }}
                  />
                  <SelectField path={[...base, "existing"]} label={t("iis.existing")} helpKey="help.iis.pool.existing" emptyLabel={t("iis.existingFail")} options={existing.slice(1)} />
                  <TextField path={[...base, "feature"]} label={t("ext.feature")} helpKey="help.iis.feature" ltr />
                </Grid>
              </Advanced>
            </>
          );
        }}
      </ListSection>

      <ListSection
        section="sites"
        path={["iis", "sites"]}
        title={t("site.section")}
        emptyText={t("site.empty")}
        addLabel={t("site.add")}
        newItem={() => ({ name: "", path: "", bindings: [{ protocol: "http", port: 80 }] })}
        cardTitle={(it, i) => text(it.name) || t("site.card", { n: i + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(it, i) => {
          const base = ["iis", "sites", i];
          return (
            <>
              <Grid>
                <TextField path={[...base, "name"]} label={t("site.name")} helpKey="help.iis.site.name" required placeholder="Acme" />
                <TextField path={[...base, "path"]} label={t("site.path")} helpKey="help.iis.site.path" hint={t("site.pathHint")} ltr required placeholder="web" />
                <TextField path={[...base, "appPool"]} label={t("site.appPool")} helpKey="help.iis.site.appPool" ltr list="iis-pools" />
              </Grid>
              <ListSection
                inline
                section="bindings"
                path={[...base, "bindings"]}
                title={t("bind.section")}
                emptyText={t("bind.empty")}
                addLabel={t("bind.add")}
                newItem={() => ({ protocol: "http", port: 80 })}
                cardTitle={(b) => bindingTitle(b)}
                removeLabel={(name) => t("system.remove", { name })}
              >
                {(b, n) => {
                  const bp = [...base, "bindings", n];
                  const https = text(b.protocol) === "https";
                  return (
                    <>
                      <Grid>
                        <SelectField path={[...bp, "protocol"]} label={t("bind.protocol")} helpKey="help.iis.binding.protocol" emptyLabel="http" options={[{ value: "https", label: "https" }]} />
                        <NumberOrPropertyField path={[...bp, "port"]} label={t("bind.port")} helpKey="help.iis.binding.port" hint={t("bind.portHint")} min={1} max={65535} invalidText={t("bind.portInvalid")} placeholder={https ? "443" : "80"} />
                        <TextField path={[...bp, "host"]} label={t("bind.host")} helpKey="help.iis.binding.host" hint={t("bind.hostHint")} ltr placeholder="www.example.com" />
                      </Grid>
                      {https && (
                        <Grid>
                          <TextField path={[...bp, "certificate"]} label={t("bind.certificate")} helpKey="help.iis.binding.certificate" hint={t("bind.certificateHint")} ltr required placeholder="[CERT_THUMBPRINT]" />
                        </Grid>
                      )}
                      <Advanced>
                        <Grid>
                          <TextField path={[...bp, "ip"]} label={t("bind.ip")} helpKey="help.iis.binding.ip" ltr placeholder="*" />
                          {https && (
                            <SelectField path={[...bp, "certificateStore"]} label={t("bind.store")} helpKey="help.iis.binding.certificateStore" emptyLabel="My" options={[{ value: "WebHosting", label: "WebHosting" }]} />
                          )}
                        </Grid>
                        {https && <BoolField path={[...bp, "requireSni"]} label={t("bind.sni")} helpKey="help.iis.binding.requireSni" />}
                      </Advanced>
                    </>
                  );
                }}
              </ListSection>
              <Advanced forceOpen={hasWebSettings(it)}>
                <Grid>
                  <SelectField path={[...base, "existing"]} label={t("iis.existing")} helpKey="help.iis.site.existing" emptyLabel={t("iis.existingFail")} options={existing.slice(1)} />
                  <TextField path={[...base, "feature"]} label={t("ext.feature")} helpKey="help.iis.feature" ltr />
                </Grid>
                <WebSettings base={base} item={it} />
              </Advanced>
            </>
          );
        }}
      </ListSection>

      <ListSection
        section="applications"
        path={["iis", "applications"]}
        title={t("iisapp.section")}
        emptyText={t("iisapp.empty")}
        addLabel={t("iisapp.add")}
        newItem={() => ({ site: "Default Web Site", path: "/", physicalPath: "" })}
        cardTitle={(it, i) => (text(it.path) ? `${text(it.site)} ${text(it.path)}`.trim() : t("iisapp.card", { n: i + 1 }))}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(it, i) => {
          const base = ["iis", "applications", i];
          const vdir = text(it.type) === "virtualDirectory";
          return (
            <>
              <Grid>
                <TextField path={[...base, "site"]} label={t("iisapp.site")} helpKey="help.iis.app.site" required list="iis-sites" />
                <TextField path={[...base, "path"]} label={t("iisapp.path")} helpKey="help.iis.app.path" hint={t("iisapp.pathHint")} ltr required placeholder="/acme" />
                <TextField path={[...base, "physicalPath"]} label={t("iisapp.physicalPath")} helpKey="help.iis.app.physicalPath" hint={t("site.pathHint")} ltr required placeholder="web" />
                <SelectField
                  path={[...base, "type"]}
                  label={t("iisapp.type")}
                  helpKey="help.iis.app.type"
                  emptyLabel={t("iisapp.typeApp")}
                  options={[{ value: "virtualDirectory", label: t("iisapp.typeVdir") }]}
                />
                {!vdir && <TextField path={[...base, "appPool"]} label={t("site.appPool")} helpKey="help.iis.app.appPool" ltr list="iis-pools" />}
              </Grid>
              <Advanced forceOpen={hasWebSettings(it)}>
                <Grid>
                  <SelectField path={[...base, "existing"]} label={t("iis.existing")} helpKey="help.iis.app.existing" emptyLabel={t("iis.existingFail")} options={existing.slice(1)} />
                  <TextField path={[...base, "feature"]} label={t("ext.feature")} helpKey="help.iis.feature" ltr />
                </Grid>
                <WebSettings base={base} item={it} />
              </Advanced>
            </>
          );
        }}
      </ListSection>
    </Advanced>
  );
}

const typeLibIds = (libs: Array<Record<string, unknown>>) => libs.map((l) => text(l.id)).filter((x) => x !== "");

/** COM registration: classes, type libraries and interfaces. GUID fields have a Generate button. */
export function ComSection() {
  const t = useT();
  const sys = useSystemStyles();
  const classes = useItemsAt(["com", "classes"]);
  const libs = useItemsAt(["com", "typeLibs"]);
  const ifaces = useItemsAt(["com", "interfaces"]);
  const open = classes.length + libs.length + ifaces.length > 0;
  return (
    <Advanced title={t("com.section")} forceOpen={open}>
      <p className={sys.note}>{t("com.intro")}</p>
      <datalist id="com-typelibs">{typeLibIds(libs).map((id) => <option key={id} value={id} />)}</datalist>

      <ListSection
        section="classes"
        path={["com", "classes"]}
        title={t("cls.section")}
        emptyText={t("cls.empty")}
        addLabel={t("cls.add")}
        newItem={() => ({ clsid: "", file: "" })}
        cardTitle={(it, i) => text(it.progId) || text(it.clsid) || t("cls.card", { n: i + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(it, i) => {
          const base = ["com", "classes", i];
          const dotnet = it.dotnet === true;
          return (
            <>
              <Grid>
                <GuidField path={[...base, "clsid"]} label={t("cls.clsid")} helpKey="help.com.class.clsid" required />
                <TextField path={[...base, "file"]} label={t("cls.file")} helpKey="help.com.class.file" ltr required placeholder="Widgets.dll" />
                <TextField path={[...base, "progId"]} label={t("cls.progId")} helpKey="help.com.class.progId" ltr placeholder="Acme.Widget.1" />
                <TextField path={[...base, "description"]} label={t("cls.description")} helpKey="help.com.class.description" />
              </Grid>
              <Advanced forceOpen={dotnet}>
                <Grid>
                  <SelectField
                    path={[...base, "type"]}
                    label={t("cls.type")}
                    helpKey="help.com.class.type"
                    emptyLabel={t("cls.typeAuto")}
                    options={[
                      { value: "inprocServer32", label: t("cls.typeInproc") },
                      { value: "localServer32", label: t("cls.typeLocal") },
                    ]}
                  />
                  <SelectField
                    path={[...base, "threadingModel"]}
                    label={t("cls.threading")}
                    helpKey="help.com.class.threadingModel"
                    emptyLabel={t("cls.threadApartment")}
                    options={[
                      { value: "free", label: t("cls.threadFree") },
                      { value: "both", label: t("cls.threadBoth") },
                      { value: "neutral", label: t("cls.threadNeutral") },
                    ]}
                  />
                  <TextField path={[...base, "versionIndependentProgId"]} label={t("cls.viProgId")} helpKey="help.com.class.versionIndependentProgId" ltr placeholder="Acme.Widget" />
                  <TextField path={[...base, "typeLib"]} label={t("cls.typeLib")} helpKey="help.com.class.typeLib" ltr list="com-typelibs" />
                </Grid>
                <BoolField path={[...base, "dotnet"]} label={t("cls.dotnet")} helpKey="help.com.class.dotnet" />
                {dotnet && (
                  <Grid>
                    <TextField path={[...base, "assembly"]} label={t("cls.assembly")} helpKey="help.com.class.assembly" ltr required placeholder="Acme.Widgets, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null" />
                    <TextField path={[...base, "class"]} label={t("cls.class")} helpKey="help.com.class.class" ltr required placeholder="Acme.Widgets.Widget" />
                    <TextField path={[...base, "runtimeVersion"]} label={t("cls.runtime")} helpKey="help.com.class.runtimeVersion" ltr placeholder="v4.0.30319" />
                  </Grid>
                )}
              </Advanced>
            </>
          );
        }}
      </ListSection>

      <ListSection
        section="typeLibs"
        path={["com", "typeLibs"]}
        title={t("tlb.section")}
        emptyText={t("tlb.empty")}
        addLabel={t("tlb.add")}
        newItem={() => ({ id: "", file: "", version: "1.0" })}
        cardTitle={(it, i) => text(it.description) || text(it.file) || t("tlb.card", { n: i + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(_, i) => {
          const base = ["com", "typeLibs", i];
          return (
            <>
              <Grid>
                <GuidField path={[...base, "id"]} label={t("tlb.id")} helpKey="help.com.typeLib.id" required />
                <TextField path={[...base, "file"]} label={t("tlb.file")} helpKey="help.com.typeLib.file" ltr required placeholder="Widgets.tlb" />
                <TextField path={[...base, "version"]} label={t("tlb.version")} helpKey="help.com.typeLib.version" ltr required placeholder="1.0" />
              </Grid>
              <Advanced>
                <Grid>
                  <TextField path={[...base, "description"]} label={t("tlb.description")} helpKey="help.com.typeLib.description" />
                  <NumberField path={[...base, "language"]} label={t("tlb.language")} helpKey="help.com.typeLib.language" hint={t("tlb.languageHint")} min={0} max={65535} invalidText={t("tlb.languageInvalid")} />
                  <TextField path={[...base, "helpDirectory"]} label={t("tlb.helpDirectory")} helpKey="help.com.typeLib.helpDirectory" ltr placeholder="help" />
                </Grid>
              </Advanced>
            </>
          );
        }}
      </ListSection>

      <ListSection
        section="interfaces"
        path={["com", "interfaces"]}
        title={t("ifc.section")}
        emptyText={t("ifc.empty")}
        addLabel={t("ifc.add")}
        newItem={() => ({ iid: "", name: "", typeLib: "" })}
        cardTitle={(it, i) => text(it.name) || text(it.iid) || t("ifc.card", { n: i + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(_, i) => {
          const base = ["com", "interfaces", i];
          return (
            <>
              <Grid>
                <GuidField path={[...base, "iid"]} label={t("ifc.iid")} helpKey="help.com.interface.iid" required />
                <TextField path={[...base, "name"]} label={t("ifc.name")} helpKey="help.com.interface.name" ltr required placeholder="IWidget" />
                <TextField path={[...base, "typeLib"]} label={t("ifc.typeLib")} helpKey="help.com.interface.typeLib" ltr required list="com-typelibs" />
              </Grid>
              <Advanced>
                <Grid>
                  <TextField path={[...base, "proxyStub"]} label={t("ifc.proxyStub")} helpKey="help.com.interface.proxyStub" hint={t("ifc.proxyStubHint")} ltr placeholder="{00020424-0000-0000-C000-000000000046}" />
                </Grid>
              </Advanced>
            </>
          );
        }}
      </ListSection>
    </Advanced>
  );
}
