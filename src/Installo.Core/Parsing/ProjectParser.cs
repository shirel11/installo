using System.Globalization;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

/// <summary>Reads an Installo YAML file into an <see cref="InstalloProject"/> with line-numbered diagnostics.</summary>
/// <remarks>User mistakes never throw; they are collected as diagnostics and parsing continues.</remarks>
public static partial class ProjectParser
{
    /// <summary>Value of <c>product.version</c> that asks the build to read the version from the main assembly.</summary>
    public const string FromAssembly = "from-assembly";

    /// <summary>Reads and parses a file.</summary>
    public static ParseResult ParseFile(string path, ParseOptions? options = null)
    {
        using var reader = new StreamReader(path);
        var length = reader.BaseStream.Length;
        if (length > YamlLimits.MaxFileBytes)
        {
            return new ParseResult(null, [new Diagnostic(ParseCodes.FileTooLarge, Severity.Error,
                $"The file is {length} bytes; a project file may be at most {YamlLimits.MaxFileBytes} bytes (5 MB).",
                new SourceLocation(path, 1, 1))]);
        }

        return Parse(reader.ReadToEnd(), path, options);
    }

    /// <summary>
    /// Parses YAML text. <paramref name="filePath"/> is used for diagnostics and to resolve relative paths.
    /// <paramref name="options"/> select a build profile and variable overrides for <c>${name}</c> references.
    /// </summary>
    public static ParseResult Parse(string yamlText, string filePath, ParseOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(yamlText);
        ArgumentException.ThrowIfNullOrEmpty(filePath);

        var ctx = new ParseContext(filePath);
        var stream = new YamlStream();
        try
        {
            // Checked first and without recursion: the loader and the walkers below recurse per nesting level.
            if (YamlLimits.Check(yamlText) is { } tooComplex)
            {
                ctx.Add(ParseCodes.TooComplex, Severity.Error, tooComplex.Message, tooComplex.Mark);
                return new ParseResult(null, ctx.Diagnostics);
            }

            stream.Load(new StringReader(yamlText));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // YamlDotNet reports some malformed input (for example unclosed flow collections) with non-Yaml exceptions.
            var mark = ex is YamlException yaml ? yaml.Start : new Mark(0, 1, 1);
            ctx.Add(ParseCodes.YamlSyntax, Severity.Error, "YAML syntax error: " + ex.Message, mark);
            return new ParseResult(null, ctx.Diagnostics);
        }

        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root)
        {
            var mark = stream.Documents.Count == 0 ? new Mark(1, 1, 1) : stream.Documents[0].RootNode.Start;
            ctx.Add(ParseCodes.WrongType, Severity.Error, "The file must contain a mapping with 'product' and 'files' at the top level.", mark);
            return new ParseResult(null, ctx.Diagnostics);
        }

        ApplyVariables(ctx, root, filePath, options ?? new ParseOptions());
        var project = ReadProject(ctx, root, filePath);
        var hasErrors = ctx.Diagnostics.Any(d => d.Severity == Severity.Error);
        return new ParseResult(hasErrors ? null : project, ctx.Diagnostics);
    }

    private static InstalloProject ReadProject(ParseContext ctx, YamlMappingNode root, string filePath)
    {
        var map = new MapReader(ctx, root, "", "schemaVersion", "product", "platform", "scope", "installDir", "files",
            "shortcuts", "registry", "environment", "services", "features", "upgrade", "properties",
            "ui", "signing", "outputs", "firewall", "urlReservations", "scheduledTasks", "configEdits", "permissions",
            "pages", "prerequisites", "bundle", "fileAssociations", "protocols", "contextMenu", "expect", "fonts", "certificates", "iis", "iniFiles", "eventLogs", "scripts", "customActions", "checks", "steps", "requirements", "drivers", "com", "instrumentation", "mergeModules", "instances", "sql", "updates", "assets", "texts", "module", "patch", "transforms");

        var schemaVersion = ReadSchemaVersion(ctx, map);
        var scope = map.Enum("scope", InstallScope.PerMachine);
        var platform = map.Enum("platform", Platform.X64);
        var installDir = map.String("installDir") ?? InstalloProject.DefaultInstallDir;

        var productMap = map.Map("product");
        var module = ReadModule(ctx, map);
        var product = module is not null
            ? ModuleProduct(module)
            : productMap is null
            ? MissingProduct(map)
            : ReadProduct(ctx, new MapReader(ctx, productMap, "product", "name", "manufacturer", "version", "upgradeCode",
                "description", "icon", "license", "helpUrl", "supportUrl", "language", "productCode"));

        var features = ReadFeatures(ctx, map.Seq("features"));
        var featureIds = features.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);

        var files = new List<FileSet>();
        var filesNode = map.Seq("files");
        if (filesNode is not null)
        {
            foreach (var item in filesNode.Children)
            {
                if (ReadFileSet(ctx, item, featureIds) is { } fs)
                {
                    files.Add(fs);
                }
            }
        }

        var filesMissing = filesNode is null ? map.Get("files") is null : filesNode.Children.Count == 0;
        if (filesMissing)
        {
            ctx.Error(ParseCodes.MissingField, "At least one file set is required in 'files'.", map.Get("files") ?? root);
        }

        var shortcuts = ReadList(map.Seq("shortcuts"), n => ReadShortcut(ctx, n));
        var registry = ReadList(map.Seq("registry"), n => ReadRegistry(ctx, n, featureIds));
        var environment = ReadList(map.Seq("environment"), n => ReadEnvironment(ctx, n, scope));
        var services = ReadList(map.Seq("services"), n => ReadService(ctx, n));
        var upgrade = ReadUpgrade(ctx, map.Map("upgrade"));
        var properties = ReadProperties(ctx, map.Map("properties"));
        var fieldIds = new HashSet<string>(StringComparer.Ordinal);
        var ui = ReadUi(ctx, map.Map("ui"), fieldIds);
        (product, ui) = ApplyUiLanguages(ctx, productMap, map.Map("ui"), product, ui);
        var assets = ReadAssets(ctx, map.Get("assets"), Path.GetDirectoryName(Path.GetFullPath(filePath)));
        var texts = ReadTexts(ctx, map.Get("texts"));
        CheckTexts(ctx, map.Get("texts"), texts, product, ui);
        var signing = ReadSigning(ctx, map.Map("signing"));
        var outputs = ReadOutputs(ctx, map.Map("outputs"));
        var firewall = ReadList(map.Seq("firewall"), n => ReadFirewall(ctx, n, featureIds));
        var urlReservations = ReadList(map.Seq("urlReservations"), n => ReadUrlReservation(ctx, n));
        var scheduledTasks = ReadList(map.Seq("scheduledTasks"), n => ReadScheduledTask(ctx, n));
        var configEdits = ReadList(map.Seq("configEdits"), n => ReadConfigEdit(ctx, n));
        var permissions = ReadList(map.Seq("permissions"), n => ReadPermission(ctx, n));
        var fonts = ReadList(map.Seq("fonts"), n => ReadFont(ctx, n, featureIds));
        var certificates = ReadList(map.Seq("certificates"), n => ReadCertificate(ctx, n, featureIds));
        var pages = ReadPages(ctx, map.Seq("pages"), fieldIds);
        CheckButtonTargets(ctx, pages);
        var prerequisites = ReadPrerequisites(ctx, map.Seq("prerequisites"));
        var bundle = ReadBundle(ctx, map.Map("bundle"), prerequisites.Count);
        var fileAssociations = ReadFileAssociations(ctx, map.Seq("fileAssociations"), featureIds);
        var protocols = ReadProtocols(ctx, map.Seq("protocols"), featureIds);
        var contextMenu = ReadContextMenu(ctx, map.Seq("contextMenu"), featureIds);
        var expect = ReadExpect(ctx, map.Seq("expect"));
        var iis = ReadIis(ctx, map.Map("iis"), featureIds);
        var iniFiles = ReadIniFiles(ctx, map.Seq("iniFiles"), featureIds);
        var eventLogs = ReadEventLogs(ctx, map.Seq("eventLogs"), featureIds);
        var scripts = ReadScripts(ctx, map.Seq("scripts"), featureIds);
        var customActions = ReadCustomActions(ctx, map.Seq("customActions"), featureIds);
        var checks = ReadChecks(ctx, map.Seq("checks"), true, pages);
        var steps = ReadSteps(ctx, map.Seq("steps"));
        var requirements = ReadRequirements(ctx, map.Map("requirements"), scope);
        var drivers = ReadDrivers(ctx, map.Seq("drivers"), featureIds, scope);
        var com = ReadCom(ctx, map.Map("com"));
        var instrumentation = ReadInstrumentation(ctx, map.Map("instrumentation"), featureIds);
        var mergeModules = ReadMergeModules(ctx, map.Seq("mergeModules"), featureIds);
        var instances = ReadInstances(ctx, map.Map("instances"), properties);
        var sql = ReadSql(ctx, map.Map("sql"), featureIds);
        var updates = ReadUpdates(ctx, map.Map("updates"));
        var patch = ReadPatch(ctx, map.Map("patch"));
        var transforms = ReadTransforms(ctx, map.Seq("transforms"));

        // Properties the project defines: 'properties', the ids of page fields and the instance property.
        var defined = new HashSet<string>(properties.Keys, StringComparer.Ordinal);
        defined.UnionWith(fieldIds);
        defined.UnionWith(ctx.SetProperties);
        if (instances.Property.Length > 0)
        {
            defined.Add(instances.Property);
        }

        ConditionProperties.Check(ctx, defined);

        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath)) ?? "";
        return new InstalloProject(schemaVersion, product, platform, scope, installDir, files, shortcuts, registry,
            environment, services, features, upgrade, properties, directory)
        {
            Ui = module is null ? ui : ui with { Style = UiStyle.None },
            Module = module,
            Patch = patch,
            Transforms = transforms,
            Signing = signing,
            Outputs = outputs,
            Firewall = firewall,
            UrlReservations = urlReservations,
            ScheduledTasks = scheduledTasks,
            ConfigEdits = configEdits,
            Permissions = permissions,
            Pages = pages,
            Prerequisites = prerequisites,
            Bundle = bundle,
            FileAssociations = fileAssociations,
            Protocols = protocols,
            ContextMenu = contextMenu,
            Expect = expect,
            Fonts = fonts,
            Certificates = certificates,
            Iis = iis,
            IniFiles = iniFiles,
            EventLogs = eventLogs,
            Scripts = scripts,
            CustomActions = customActions,
            Checks = checks,
            Steps = steps,
            Requirements = requirements,
            Drivers = drivers,
            Com = com,
            Instrumentation = instrumentation,
            MergeModules = mergeModules,
            Instances = instances,
            Sql = sql,
            Updates = updates,
            Assets = assets,
            Texts = texts,
            Locations = ctx.Locations,
        };
    }

    private static int ReadSchemaVersion(ParseContext ctx, MapReader map)
    {
        var version = map.Int("schemaVersion", InstalloProject.CurrentSchemaVersion);
        if (version != InstalloProject.CurrentSchemaVersion)
        {
            ctx.Error(ParseCodes.UnsupportedSchema,
                $"Unsupported schemaVersion {version}. This version of Installo understands schemaVersion {InstalloProject.CurrentSchemaVersion}.",
                map.Get("schemaVersion")!);
        }

        return version;
    }

    private static ProductInfo MissingProduct(MapReader root)
    {
        if (root.Get("product") is null)
        {
            root.Missing("product");
        }

        return new ProductInfo("", "", default, Guid.Empty);
    }

    private static ProductInfo ReadProduct(ParseContext ctx, MapReader map)
    {
        var name = map.String("name", required: true) ?? "";
        var manufacturer = map.String("manufacturer", required: true) ?? "";

        var version = default(MsiVersion);
        var fromAssembly = false;
        var versionText = map.String("version", required: true);
        if (versionText is not null)
        {
            var node = map.Get("version")!;
            if (string.Equals(versionText, FromAssembly, StringComparison.OrdinalIgnoreCase))
            {
                fromAssembly = true;
            }
            else if (MsiVersion.TryParse(versionText, out version, out var error))
            {
                if (version.RevisionWarning is { } warning)
                {
                    ctx.Warning(ParseCodes.RevisionIgnored, warning, node);
                }
            }
            else
            {
                ctx.Error(ParseCodes.InvalidVersion, error!, node);
            }
        }

        var upgradeCode = Guid.Empty;
        var codeNode = map.Get("upgradeCode");
        var codeText = map.String("upgradeCode");
        if (codeText is not null)
        {
            if (!Guid.TryParse(codeText, out upgradeCode) || upgradeCode == Guid.Empty)
            {
                upgradeCode = Guid.Empty;
                ctx.Error(ParseCodes.InvalidGuid,
                    $"'product.upgradeCode' value '{codeText}' is not a valid GUID. Example: {Guid.NewGuid().ToString().ToUpperInvariant()}",
                    codeNode!);
            }
        }
        else if (codeNode is null)
        {
            ctx.Error(ParseCodes.MissingUpgradeCode,
                $"Missing required field 'product.upgradeCode'. Generate it once and never change it; you can paste this: upgradeCode: {Guid.NewGuid().ToString().ToUpperInvariant()}",
                map.Node);
        }

        return new ProductInfo(
            name,
            manufacturer,
            version,
            upgradeCode,
            map.String("description"),
            map.String("icon"),
            map.String("license"),
            map.String("helpUrl"),
            map.String("supportUrl"),
            ReadProductLanguage(ctx, map),
            fromAssembly)
        {
            ProductCode = ReadProductCode(ctx, map, upgradeCode),
        };
    }

    // product.productCode: "auto" (or missing) derives a ProductCode per version (major upgrade); a GUID fixes it (minor upgrade / patch).
    private static Guid? ReadProductCode(ParseContext ctx, MapReader map, Guid upgradeCode)
    {
        var text = map.String("productCode");
        if (text is null || string.Equals(text.Trim(), "auto", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var node = map.Get("productCode")!;
        if (!Guid.TryParse(text, out var code) || code == Guid.Empty)
        {
            ctx.Error(ParseCodes.InvalidGuid,
                $"'product.productCode' value '{text}' is not a valid GUID. Use 'auto' for a new ProductCode per version (major upgrade), or a GUID to keep it fixed (minor upgrade or patch). Example: {Guid.NewGuid().ToString().ToUpperInvariant()}",
                node);
            return null;
        }

        if (code == upgradeCode)
        {
            ctx.Error(Installo.Core.Build.MinorUpgradeCodes.ProductCodeIsUpgradeCode,
                "'product.productCode' must not be the same GUID as 'product.upgradeCode'. The UpgradeCode identifies the product family, the ProductCode one specific product; use two different GUIDs.",
                node);
            return null;
        }

        return code;
    }

    private static string? CheckFeature(ParseContext ctx, MapReader map, ISet<string> featureIds)
    {
        var feature = map.String("feature");
        if (feature is not null && !featureIds.Contains(feature))
        {
            var hint = EditDistance.Closest(feature, featureIds);
            var suggestion = hint is null ? "" : $" Did you mean '{hint}'?";
            ctx.Error(ParseCodes.UnknownFeature,
                $"Unknown feature '{feature}'.{suggestion} Declared features: {string.Join(", ", featureIds)}.", map.Get("feature")!);
        }

        return feature;
    }

    private static FileSet? ReadFileSet(ParseContext ctx, YamlNode item, ISet<string> featureIds)
    {
        if (item is YamlScalarNode { Value: { Length: > 0 } shorthand })
        {
            return ctx.At(new FileSet(shorthand, "", []), item);
        }

        if (item is not YamlMappingNode node)
        {
            ctx.Error(ParseCodes.WrongType, "Each entry in 'files' must be a mapping with a 'source' (or just the source path as text).", item);
            return null;
        }

        var map = new MapReader(ctx, node, "files[]", "source", "target", "exclude", "feature");
        var source = map.String("source", required: true);
        var target = map.String("target") ?? "";
        var exclude = map.StringList("exclude");
        var feature = CheckFeature(ctx, map, featureIds);
        return source is null ? null : ctx.At(new FileSet(source, target, exclude, feature), item);
    }

    private static ShortcutSpec? ReadShortcut(ParseContext ctx, YamlNode item)
    {
        if (!AsMap(ctx, item, "shortcuts", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "shortcuts[]", "name", "target", "location", "arguments", "description", "icon", "workingDirectory");
        var name = map.String("name", required: true);
        var target = map.String("target", required: true);
        var location = map.Enum("location", ShortcutLocation.StartMenu);
        var spec = new ShortcutSpec(name ?? "", target ?? "", location, map.String("arguments"), map.String("description"),
            map.String("icon"), map.String("workingDirectory"));
        return name is null || target is null ? null : ctx.At(spec, item);
    }

    private static RegistrySpec? ReadRegistry(ParseContext ctx, YamlNode item, ISet<string> featureIds)
    {
        if (!AsMap(ctx, item, "registry", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "registry[]", "root", "key", "name", "value", "type", "feature");
        if (map.Get("root") is null)
        {
            map.Missing("root");
        }

        var root = map.Enum("root", RegistryRoot.Hklm);
        var key = map.String("key", required: true);
        var name = map.String("name");
        var value = map.String("value", allowEmpty: true);
        if (map.Get("value") is null)
        {
            map.Missing("value");
        }

        var type = map.Enum("type", RegistryValueType.String);
        var feature = CheckFeature(ctx, map, featureIds);
        if (value is not null && map.Get("value") is { } valueNode)
        {
            ValidateRegistryValue(ctx, type, value, valueNode);
        }

        return key is null || value is null ? null : ctx.At(new RegistrySpec(root, key, name, value, type, feature), item);
    }

    private static void ValidateRegistryValue(ParseContext ctx, RegistryValueType type, string value, YamlNode node)
    {
        var ok = type switch
        {
            RegistryValueType.Dword => uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _),
            RegistryValueType.Qword => ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _),
            RegistryValueType.Binary => value.Length % 2 == 0 && value.All(Uri.IsHexDigit),
            _ => true,
        };

        if (!ok)
        {
            var expected = type switch
            {
                RegistryValueType.Dword => "an unsigned 32-bit number",
                RegistryValueType.Qword => "an unsigned 64-bit number",
                _ => "an even-length hex string such as 0A1B",
            };
            ctx.Error(ParseCodes.InvalidValue, $"Registry value '{value}' is not valid for type '{MapReader.Display(type)}': expected {expected}.", node);
        }
    }

    private static EnvironmentSpec? ReadEnvironment(ParseContext ctx, YamlNode item, InstallScope scope)
    {
        if (!AsMap(ctx, item, "environment", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "environment[]", "name", "value", "action", "system");
        var name = map.String("name", required: true);
        var value = map.String("value", required: true);
        var action = map.Enum("action", EnvironmentAction.Set);
        var system = map.Bool("system", scope != InstallScope.PerUser);
        return name is null || value is null ? null : new EnvironmentSpec(name, value, action, system);
    }

    private static ServiceSpec? ReadService(ParseContext ctx, YamlNode item)
    {
        if (!AsMap(ctx, item, "services", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "services[]", "name", "displayName", "description", "executable", "arguments",
            "account", "password", "start", "dependencies", "recovery");
        var name = map.String("name", required: true);
        var executable = map.String("executable", required: true);
        var spec = new ServiceSpec(name ?? "", map.String("displayName"), map.String("description"), executable ?? "",
            map.String("arguments"), map.String("account") ?? ServiceSpec.DefaultAccount, map.String("password"),
            map.Enum("start", ServiceStart.Auto), map.StringList("dependencies"))
        {
            Recovery = ReadServiceRecovery(ctx, map.Map("recovery")),
        };
        return name is null || executable is null ? null : ctx.At(spec, item);
    }

    private static ServiceRecoverySpec? ReadServiceRecovery(ParseContext ctx, YamlMappingNode? node)
    {
        if (node is null)
        {
            return null;
        }

        var map = new MapReader(ctx, node, "services[].recovery", "first", "second", "later", "restartDelaySeconds", "resetAfterDays", "command");
        var first = map.Enum("first", ServiceFailureAction.None);
        var second = map.Enum("second", ServiceFailureAction.None);
        var later = map.Enum("later", ServiceFailureAction.None);
        var delay = map.Int("restartDelaySeconds", 60);
        var reset = map.Int("resetAfterDays", 1);
        var command = map.String("command");
        var runs = first == ServiceFailureAction.Run || second == ServiceFailureAction.Run || later == ServiceFailureAction.Run;
        if (runs && command is null)
        {
            ctx.Error(ParseCodes.InvalidServiceRecovery, "A 'run' recovery action needs 'command', for example command: \"[INSTALLDIR]notify.exe\".", node);
        }
        else if (!runs && command is not null)
        {
            ctx.Warning(ParseCodes.InvalidServiceRecovery, "'recovery.command' is ignored because no recovery action is 'run'.", map.Get("command")!);
            command = null;
        }

        if (delay > 2_000_000)
        {
            ctx.Error(ParseCodes.InvalidServiceRecovery, $"'recovery.restartDelaySeconds' {delay} is too large. Use at most 2000000 seconds.", map.Get("restartDelaySeconds")!);
            delay = 60;
        }

        if (reset > 24_000)
        {
            ctx.Error(ParseCodes.InvalidServiceRecovery, $"'recovery.resetAfterDays' {reset} is too large. Use at most 24000 days.", map.Get("resetAfterDays")!);
            reset = 1;
        }

        return new ServiceRecoverySpec(first, second, later, delay, reset, command);
    }

    private static UpgradeSpec ReadUpgrade(ParseContext ctx, YamlMappingNode? node)
    {
        if (node is null)
        {
            return new UpgradeSpec();
        }

        var map = new MapReader(ctx, node, "upgrade", "allowDowngrade", "allowSameVersionUpgrade", "baseline", "replace");
        return new UpgradeSpec(map.Bool("allowDowngrade", false), map.Bool("allowSameVersionUpgrade", false))
        {
            Baseline = map.String("baseline"),
            Replace = map.Enum("replace", UpgradeReplace.All),
        };
    }

    private static IReadOnlyDictionary<string, string> ReadProperties(ParseContext ctx, YamlMappingNode? node)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (node is null)
        {
            return result;
        }

        foreach (var (k, v) in node.Children)
        {
            if (k is YamlScalarNode { Value: { Length: > 0 } key } && v is YamlScalarNode value)
            {
                result[key] = value.Value ?? "";
            }
            else
            {
                ctx.Error(ParseCodes.WrongType, "Each entry in 'properties' must be 'NAME: text value'.", k);
            }
        }

        return result;
    }

    private static bool AsMap(ParseContext ctx, YamlNode item, string section, out YamlMappingNode node)
    {
        if (item is YamlMappingNode map)
        {
            node = map;
            return true;
        }

        ctx.Error(ParseCodes.WrongType, $"Each entry in '{section}' must be a mapping (key: value pairs).", item);
        node = null!;
        return false;
    }

    private static List<T> ReadList<T>(YamlSequenceNode? seq, Func<YamlNode, T?> read) where T : class
    {
        var list = new List<T>();
        if (seq is not null)
        {
            foreach (var item in seq.Children)
            {
                if (read(item) is { } value)
                {
                    list.Add(value);
                }
            }
        }

        return list;
    }
}
