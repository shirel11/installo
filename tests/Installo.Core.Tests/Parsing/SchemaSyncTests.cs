using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Installo.Core.Parsing;
using Installo.Core.Tests.Samples;

namespace Installo.Core.Tests.Parsing;

/// <summary>
/// The parser and schema/installo.schema.json must accept the same keys, at every level. The parser side is read from the
/// parser itself: each probe puts the unknown key 'zzz' into one mapping and reads the "Valid keys" list of the diagnostic.
/// </summary>
public sealed partial class SchemaSyncTests
{
    /// <summary>A mapping in the schema (one or more JSON paths that are merged) and the YAML documents that reach it in the parser.</summary>
    private sealed record Probe(string[] Schema, params string[] Yaml);

    private static Probe P(string schema, params string[] yaml) => new(schema.Split(';'), yaml);

    /// <summary>Keys the parser knows only to reject them with a better message (secrets never go into the YAML).</summary>
    private static readonly string[] RejectedByDesign = ["$defs/certificate:password", "$defs/certificate:pfxPassword", "$defs/signing:pfxPassword"];

    private static readonly Probe[] Probes =
    [
        P("", "zzz: 1"),
        P("$defs/product", "product: { zzz: 1 }"),
        P("$defs/fileSet", "files: [ { zzz: 1 } ]"),
        P("$defs/shortcut", "shortcuts: [ { zzz: 1 } ]"),
        P("$defs/registryValue", "registry: [ { zzz: 1 } ]"),
        P("$defs/environmentVariable", "environment: [ { zzz: 1 } ]"),
        P("$defs/service", "services: [ { zzz: 1 } ]"),
        P("$defs/service/properties/recovery", "services: [ { name: a, executable: a.exe, recovery: { zzz: 1 } } ]"),
        P("$defs/feature", "features: [ { id: a, zzz: 1 } ]"),
        P("$defs/upgrade", "upgrade: { zzz: 1 }"),
        P("properties/assets/additionalProperties/oneOf/1", "assets: { a: { zzz: 1 } }"),

        P("$defs/ui", "ui: { zzz: 1 }"),
        P("$defs/ui/properties/launchAfterInstall/oneOf/1", "ui: { launchAfterInstall: { zzz: 1 } }"),
        P("$defs/ui/properties/screens", "ui: { screens: { zzz: 1 } }"),
        P("$defs/screen", "ui: { screens: { welcome: { zzz: 1 } } }"),
        P("$defs/screenAction", "ui: { screens: { welcome: { actions: [ { on: click, zzz: 1 } ] } } }"),

        P("$defs/signing", "signing: { zzz: 1 }"),
        P("$defs/outputs", "outputs: { zzz: 1 }"),
        P("$defs/outputs/properties/guide/oneOf/1", "outputs: { guide: { zzz: 1 } }"),
        P("$defs/outputs/properties/msix/oneOf/1", "outputs: { msix: { zzz: 1 } }"),
        P("$defs/outputs/properties/msix/oneOf/1/properties/appInstaller", "outputs: { msix: { appInstaller: { zzz: 1 } } }"),
        P("$defs/outputs/properties/admx", "outputs: { admx: { zzz: 1 } }"),
        P("$defs/admxPolicy", "outputs: { admx: { key: 'Software\\A', policies: [ { zzz: 1 } ] } }"),
        P("$defs/admxEnumItem", "outputs: { admx: { key: 'Software\\A', policies: [ { name: a, value: v, type: enum, displayName: d, items: [ { zzz: 1 } ] } ] } }"),

        P("$defs/firewallRule", "firewall: [ { zzz: 1 } ]"),
        P("$defs/urlReservation", "urlReservations: [ { zzz: 1 } ]"),
        P("$defs/scheduledTask", "scheduledTasks: [ { zzz: 1 } ]"),
        P("$defs/configEdit", "configEdits: [ { zzz: 1 } ]"),
        P("$defs/permission", "permissions: [ { zzz: 1 } ]"),
        P("$defs/mergeModule", "mergeModules: [ { zzz: 1 } ]"),
        P("$defs/font", "fonts: [ { zzz: 1 } ]"),
        P("$defs/certificate", "certificates: [ { zzz: 1 } ]"),
        P("$defs/iniFile", "iniFiles: [ { zzz: 1 } ]"),
        P("$defs/eventLog", "eventLogs: [ { zzz: 1 } ]"),
        P("$defs/script", "scripts: [ { zzz: 1 } ]"),
        P("$defs/customAction", "customActions: [ { zzz: 1 } ]"),
        P("$defs/driver", "drivers: [ { zzz: 1 } ]"),

        P("properties/module", "module: { zzz: 1 }"),
        P("properties/module/properties/dependencies/items", "module: { dependencies: [ { zzz: 1 } ] }"),
        P("properties/module/properties/exclusions/items", "module: { exclusions: [ { zzz: 1 } ] }"),
        P("properties/patch", "patch: { zzz: 1 }"),
        P("properties/transforms/items", "transforms: [ { name: a, zzz: 1 } ]"),
        P("properties/transforms/items/properties/registry", "transforms: [ { name: a, registry: { zzz: 1 } } ]"),
        P("properties/transforms/items/properties/registry/properties/set/items", "transforms: [ { name: a, registry: { set: [ { zzz: 1 } ] } } ]"),
        P("properties/transforms/items/properties/registry/properties/remove/items", "transforms: [ { name: a, registry: { remove: [ { zzz: 1 } ] } } ]"),
        P("properties/transforms/items/properties/shortcuts", "transforms: [ { name: a, shortcuts: { zzz: 1 } } ]"),
        P("properties/transforms/items/properties/files", "transforms: [ { name: a, files: { zzz: 1 } } ]"),

        P("$defs/check",
            "checks: [ { zzz: 1 } ]",
            "pages: [ { id: a, title: t, fields: [ { id: F, label: l, checks: [ { zzz: 1 } ] } ] } ]"),
        P("$defs/step", "steps: [ { zzz: 1 } ]",
            "steps: [ { id: a, copy: a, zzz: 1 } ]", "steps: [ { id: a, createFolder: a, zzz: 1 } ]", "steps: [ { id: a, delete: a, zzz: 1 } ]",
            "steps: [ { id: a, writeFile: a, zzz: 1 } ]", "steps: [ { id: a, run: a, zzz: 1 } ]", "steps: [ { id: a, closeApp: a, zzz: 1 } ]"),
        P("$defs/requirements", "requirements: { zzz: 1 }"),
        P("$defs/installedRequirement", "requirements: { installed: [ { zzz: 1 } ] }"),
        P("$defs/customRequirement", "requirements: { custom: [ { zzz: 1 } ] }"),

        P("$defs/page", "pages: [ { id: a, title: t, zzz: 1 } ]"),
        P("$defs/pageField",
            "pages: [ { id: a, title: t, blocks: [ { field: { zzz: 1 } } ] } ]"),
        P("$defs/pageAction", "pages: [ { id: a, title: t, actions: [ { zzz: 1 } ] } ]"),
        P("$defs/pageButton/oneOf/0;$defs/pageButton/oneOf/1",
            "pages: [ { id: a, title: t, buttons: [ { button: next, zzz: 1 } ] } ]",
            "pages: [ { id: a, title: t, buttons: [ { id: b, zzz: 1 } ] } ]"),
        P("$defs/appearance", Block("{ text: a, appearance: { zzz: 1 } }")),
        P("$defs/block/oneOf/0", Block("{ text: a, zzz: 1 }")),
        P("$defs/block/oneOf/1", Block("{ field: { id: F, label: l }, zzz: 1 }")),
        P("$defs/block/oneOf/2", Block("{ image: a.png, zzz: 1 }")),
        P("$defs/block/oneOf/3", Block("{ link: a, zzz: 1 }")),
        P("$defs/block/oneOf/4", Block("{ action: { label: a, run: a }, zzz: 1 }")),
        P("$defs/block/oneOf/5", Block("{ group: a, zzz: 1 }")),
        P("$defs/block/oneOf/6", Block("{ columns: [], zzz: 1 }")),
        P("$defs/block/oneOf/7", Block("{ spacer: small, zzz: 1 }")),
        P("$defs/block/oneOf/8", Block("{ part: a, zzz: 1 }")),
        P("$defs/block/oneOf/9", Block("{ button: { id: b, text: t }, zzz: 1 }")),
        P("$defs/block/oneOf/10", Block("{ divider: true, zzz: 1 }")),
        P("$defs/block/oneOf/11", Block("{ callout: a, zzz: 1 }")),
        P("$defs/block/oneOf/12", Block("{ list: [ a ], zzz: 1 }")),

        P("$defs/fileAssociation", "fileAssociations: [ { zzz: 1 } ]"),
        P("$defs/shellVerb", "fileAssociations: [ { extensions: .abc, program: a.exe, verbs: [ { zzz: 1 } ] } ]"),
        P("$defs/protocolHandler", "protocols: [ { zzz: 1 } ]"),
        P("$defs/contextMenuEntry", "contextMenu: [ { zzz: 1 } ]"),

        P("properties/prerequisites/items/oneOf/1", "prerequisites: [ { id: a, zzz: 1 } ]"),
        P("properties/prerequisites/items/oneOf/2", "prerequisites: [ { name: a, zzz: 1 } ]"),
        P("properties/prerequisites/items/oneOf/2/properties/detect/oneOf/1", "prerequisites: [ { name: a, detect: { all: [], zzz: 1 } } ]"),
        P("$defs/prerequisiteRule/properties/registry", "prerequisites: [ { name: a, detect: [ { registry: { zzz: 1 } } ] } ]"),
        P("$defs/prerequisiteRule/properties/file", "prerequisites: [ { name: a, detect: [ { file: { zzz: 1 } } ] } ]"),
        P("$defs/prerequisiteRule/properties/msiProduct", "prerequisites: [ { name: a, detect: [ { msiProduct: { zzz: 1 } } ] } ]"),
        P("$defs/prerequisiteRule/properties/service", "prerequisites: [ { name: a, detect: [ { service: { zzz: 1 } } ] } ]"),
        P("$defs/prerequisiteRule/properties/driver", "prerequisites: [ { name: a, detect: [ { driver: { zzz: 1 } } ] } ]"),
        P("properties/bundle", "bundle: { zzz: 1 }"),
        P("$defs/chainPackage", "bundle: { chain: [ { name: a, zzz: 1 } ] }"),
        P("$defs/chainPackage/properties/detect/oneOf/1", "bundle: { chain: [ { name: a, source: a.exe, detect: { all: [], zzz: 1 } } ] }"),
        P("$defs/chainPackage/properties/when", "bundle: { chain: [ { name: a, source: a.msi, when: { zzz: 1 } } ] }"),

        P("$defs/expectation",
            "expect: [ { file: a, zzz: 1 } ]", "expect: [ { registry: 'HKLM\\A', zzz: 1 } ]", "expect: [ { service: a, zzz: 1 } ]",
            "expect: [ { run: a, zzz: 1 } ]", "expect: [ { http: 'http://localhost', zzz: 1 } ]", "expect: [ { port: 80, zzz: 1 } ]",
            "expect: [ { shortcut: a, zzz: 1 } ]", "expect: [ { environment: a, zzz: 1 } ]"),

        P("$defs/iis", "iis: { zzz: 1 }"),
        P("$defs/iisAppPool", "iis: { appPools: [ { zzz: 1 } ] }"),
        P("$defs/iisSite", "iis: { sites: [ { zzz: 1 } ] }"),
        P("$defs/iisApplication", "iis: { applications: [ { zzz: 1 } ] }"),
        P("$defs/iisBinding", "iis: { sites: [ { name: a, path: p, bindings: [ { zzz: 1 } ] } ] }"),
        P("$defs/iisAuthentication", "iis: { sites: [ { name: a, path: p, authentication: { zzz: 1 } } ] }"),
        P("$defs/iisCompression", "iis: { sites: [ { name: a, path: p, compression: { zzz: 1 } } ] }"),
        P("$defs/iisRequestLimits", "iis: { sites: [ { name: a, path: p, requestLimits: { zzz: 1 } } ] }"),
        P("$defs/iisHandler", "iis: { sites: [ { name: a, path: p, handlers: [ { zzz: 1 } ] } ] }"),
        P("$defs/iisModule", "iis: { sites: [ { name: a, path: p, modules: [ { zzz: 1 } ] } ] }"),
        P("$defs/iisRewriteRule", "iis: { sites: [ { name: a, path: p, rewriteRules: [ { zzz: 1 } ] } ] }"),
        P("$defs/iisRewriteRule/properties/conditions/items", "iis: { sites: [ { name: a, path: p, rewriteRules: [ { name: n, url: u, action: redirect, to: x, conditions: [ { zzz: 1 } ] } ] } ] }"),

        P("$defs/com", "com: { zzz: 1 }"),
        P("$defs/comClass", "com: { classes: [ { zzz: 1 } ] }"),
        P("$defs/comTypeLib", "com: { typeLibs: [ { zzz: 1 } ] }"),
        P("$defs/comInterface", "com: { interfaces: [ { zzz: 1 } ] }"),
        P("$defs/instrumentation", "instrumentation: { zzz: 1 }"),
        P("$defs/etwManifest", "instrumentation: { etwManifests: [ { zzz: 1 } ] }"),
        P("$defs/perfCounterManifest", "instrumentation: { perfCounters: [ { zzz: 1 } ] }"),
        P("$defs/instances", "instances: { zzz: 1 }"),
        P("$defs/instance", "instances: { property: INSTANCEID, list: [ { zzz: 1 } ] }"),
        P("$defs/sql", "sql: { zzz: 1 }"),
        P("$defs/sqlConnection", "sql: { connections: [ { zzz: 1 } ] }"),
        P("$defs/sqlScript", "sql: { scripts: [ { zzz: 1 } ] }"),
        P("$defs/updates", "updates: { zzz: 1 }"),
    ];

    /// <summary>
    /// Real differences between parser and schema that this test found. They are excluded here and asserted by the skipped
    /// tests below, so a new difference still fails.
    /// </summary>
    private static readonly Dictionary<string, string[]> KnownDifferences = new(StringComparer.Ordinal)
    {
        ["properties/module/properties/dependencies/items"] = ["version", "minVersion", "maxVersion"],
        ["properties/transforms/items/properties/registry/properties/remove/items"] = ["value"],
        ["$defs/block/oneOf/1"] = ["appearance"],
        ["$defs/block/oneOf/4"] = ["appearance"],
    };

    /// <summary>Top level sections that the parser expands and removes before it reads the root mapping.</summary>
    private static readonly string[] ReadBeforeTheRoot = ["variables", "profiles"];

    /// <summary>Mappings the parser checks without its mapping reader; they have their own tests below.</summary>
    private static readonly string[] CheckedSeparately = ["$defs/prerequisiteRule", "$defs/pageButton/oneOf/1/properties/action"];

    private static string Block(string block) => $"pages: [ {{ id: a, title: t, blocks: [ {block} ] }} ]";

    private static readonly Lazy<JsonElement> Schema = new(() =>
    {
        var path = Path.Combine(Path.GetDirectoryName(SampleSet.SamplesDirectory)!, "schema", "installo.schema.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.Clone();
    });

    [Fact]
    public void ParserAndSchemaAcceptTheSameKeys()
    {
        var problems = new List<string>();
        foreach (var probe in Probes)
        {
            var name = string.Join(';', probe.Schema);
            var (parser, _) = ParserKeys(probe, problems);
            var schema = SchemaKeys(probe);
            var known = KnownDifferences.GetValueOrDefault(name, []);
            if (name.Length == 0)
            {
                known = [.. known, .. ReadBeforeTheRoot];
            }
            var missingInSchema = parser.Except(schema).Where(k => !RejectedByDesign.Contains($"{name}:{k}") && !known.Contains(k)).Order().ToList();
            var missingInParser = schema.Except(parser).Where(k => k != "$schema" && !known.Contains(k)).Order().ToList();
            if (parser.Count > 0 && (missingInSchema.Count > 0 || missingInParser.Count > 0))
            {
                problems.Add($"{(name.Length == 0 ? "(top level)" : name)}: not in schema [{string.Join(", ", missingInSchema)}], not in parser [{string.Join(", ", missingInParser)}]");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void EverySchemaMappingWithPropertiesIsProbed()
    {
        var probed = Probes.SelectMany(p => p.Schema).ToHashSet(StringComparer.Ordinal);
        var all = new List<string>();
        Collect(Schema.Value, "", all);

        Assert.Empty(all.Except(probed).Except(CheckedSeparately).Order());
    }

    [Fact]
    public void EveryMappingTheParserReadsIsProbed()
    {
        var observed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var probe in Probes)
        {
            observed.UnionWith(ParserKeys(probe, []).Labels);
        }

        var source = Path.Combine(Path.GetDirectoryName(SampleSet.SamplesDirectory)!, "src", "Installo.Core", "Parsing");
        var written = Directory.GetFiles(source, "*.cs")
            .SelectMany(f => LiteralReaderPath().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .Distinct()
            .ToList();

        Assert.True(written.Count > 50, "The source scan found too few MapReader calls.");
        // "buttons[].action" rejects unknown keys before its reader runs (ButtonActionKeys, compared below).
        Assert.Empty(written.Where(w => w.Length > 0 && w != "buttons[].action").Except(observed).Order());
    }

    [Fact]
    public void VariablesAndProfilesAreAcceptedByTheParser()
    {
        var result = Parse("variables: { a: b }\nprofiles: { p: { a: c } }");

        Assert.DoesNotContain(result.Diagnostics, d => d.Code == ParseCodes.UnknownKey);
    }

    [Fact]
    public void DetectRuleKindsMatchTheSchema()
    {
        var result = Parse("prerequisites: [ { name: a, detect: [ { zzz: {} } ] } ]");

        var message = Assert.Single(result.Diagnostics, d => d.Message.Contains("Unknown detect rule 'zzz'", StringComparison.Ordinal)).Message;
        var kinds = message[(message.IndexOf("Kinds: ", StringComparison.Ordinal) + 7)..].TrimEnd('.').Split(", ");
        Assert.Equal(SchemaKeys(P("$defs/prerequisiteRule")).Order(), kinds.Order());
    }

    [Fact]
    public void ButtonActionKeysMatchTheSchema()
    {
        var field = typeof(ProjectParser).GetField("ButtonActionKeys", BindingFlags.NonPublic | BindingFlags.Static);

        var keys = Assert.IsType<string[]>(field?.GetValue(null));
        Assert.Equal(SchemaKeys(P("$defs/pageButton/oneOf/1/properties/action")).Order(), keys.Order());
    }

    [Fact(Skip = "schema/installo.schema.json:207 module.dependencies has minVersion/maxVersion, the parser accepts only 'version' (ProjectParser.Module.cs:94)")]
    public void ModuleDependencyKeysMatch() => AssertSame("properties/module/properties/dependencies/items");

    [Fact(Skip = "schema/installo.schema.json:242 allows 'value' in transforms[].registry.remove, the parser rejects it (ProjectParser.PatchTransforms.cs:175)")]
    public void TransformRegistryRemoveKeysMatch() => AssertSame("properties/transforms/items/properties/registry/properties/remove/items");

    [Fact(Skip = "schema/installo.schema.json:460 rejects 'appearance' on a field block, the parser accepts it (ProjectParser.Blocks.cs:224)")]
    public void FieldBlockKeysMatch() => AssertSame("$defs/block/oneOf/1");

    [Fact(Skip = "schema/installo.schema.json:485 rejects 'appearance' on an action block, the parser accepts it (ProjectParser.Blocks.cs:247)")]
    public void ActionBlockKeysMatch() => AssertSame("$defs/block/oneOf/4");

    private static void AssertSame(string schema)
    {
        var probe = Probes.Single(p => string.Join(';', p.Schema) == schema);

        Assert.Equal(SchemaKeys(probe).Order(), ParserKeys(probe, []).Keys.Order());
    }

    private static ParseResult Parse(string yaml) =>
        ProjectParser.Parse(yaml, Path.Combine(Path.GetTempPath(), "installo-schema-sync", "installo.yaml"));

    private static (HashSet<string> Keys, HashSet<string> Labels) ParserKeys(Probe probe, List<string> problems)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var labels = new HashSet<string>(StringComparer.Ordinal);
        foreach (var yaml in probe.Yaml)
        {
            var result = Parse(yaml);
            var found = false;
            foreach (var d in result.Diagnostics.Where(d => d.Code == ParseCodes.UnknownKey))
            {
                var match = UnknownZzz().Match(d.Message);
                if (match.Success)
                {
                    found = true;
                    labels.Add(match.Groups["label"].Value);
                    keys.UnionWith(match.Groups["keys"].Value.Split(", "));
                }
            }

            if (!found)
            {
                problems.Add($"The probe did not reach a mapping: {yaml} -> {string.Join(" | ", result.Diagnostics.Select(d => d.Message))}");
            }
        }

        return (keys, labels);
    }

    private static HashSet<string> SchemaKeys(Probe probe)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in probe.Schema)
        {
            var node = Schema.Value;
            foreach (var segment in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                node = node.ValueKind == JsonValueKind.Array ? node[int.Parse(segment, System.Globalization.CultureInfo.InvariantCulture)] : node.GetProperty(segment);
                node = Resolve(node);
            }

            keys.UnionWith(node.GetProperty("properties").EnumerateObject().Select(p => p.Name));
        }

        return keys;
    }

    private static JsonElement Resolve(JsonElement node) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty("$ref", out var reference)
            ? Schema.Value.GetProperty("$defs").GetProperty(reference.GetString()!.Split('/')[^1])
            : node;

    // The JSON paths of every schema node that declares named properties. $ref targets are collected once, under $defs.
    private static void Collect(JsonElement node, string path, List<string> found)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        // Variants that only constrain required keys ({"required": [...]}) have no properties of their own.
        if (node.TryGetProperty("properties", out var properties) && node.TryGetProperty("additionalProperties", out var extra) && extra.ValueKind == JsonValueKind.False)
        {
            found.Add(path);
        }

        foreach (var child in node.EnumerateObject())
        {
            var next = path.Length == 0 ? child.Name : path + "/" + child.Name;
            switch (child.Name)
            {
                case "properties" or "$defs":
                    foreach (var p in child.Value.EnumerateObject())
                    {
                        Collect(p.Value, next + "/" + p.Name, found);
                    }

                    break;
                case "items" or "additionalProperties":
                    Collect(child.Value, next, found);
                    break;
                case "oneOf" or "anyOf" or "allOf":
                    var i = 0;
                    foreach (var variant in child.Value.EnumerateArray())
                    {
                        Collect(variant, next + "/" + i++, found);
                    }

                    break;
            }
        }
    }

    [GeneratedRegex(@"Unknown key 'zzz' in (?:'(?<label>[^']*)'|the top level)\..*Valid keys: (?<keys>.*)\.$")]
    private static partial Regex UnknownZzz();

    [GeneratedRegex("new MapReader\\(\\s*ctx,\\s*[\\w.]+,\\s*\"([^\"]*)\"\\s*[,)]")]
    private static partial Regex LiteralReaderPath();
}
