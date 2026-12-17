using System.Text;
using Installo.Core.Build.Ui;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

public static partial class ProjectParser
{
    /// <summary>True when <paramref name="name"/> is a valid user variable name: letters, digits, '_', '-' and '.', starting with a letter or '_'.</summary>
    public static bool IsValidVariableName(string name) =>
        name.Length > 0 && (char.IsAsciiLetter(name[0]) || name[0] == '_')
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.')
        && !IsReservedVariableName(name);

    private static bool IsReservedVariableName(string name) =>
        name.StartsWith("git.", StringComparison.OrdinalIgnoreCase) || name.StartsWith("env", StringComparison.OrdinalIgnoreCase) && name.Length > 3 && name[3] == ':';

    /// <summary>
    /// Removes the <c>variables</c> and <c>profiles</c> sections from the root and replaces every <c>${name}</c> in the other scalar values.
    /// This runs on the parsed YAML nodes, not on the text, so line and column numbers stay correct. Keys are never changed.
    /// </summary>
    private static void ApplyVariables(ParseContext ctx, YamlMappingNode root, string filePath, ParseOptions options)
    {
        var variablesNode = Take(root, "variables");
        var profilesNode = Take(root, "profiles");
        var assetsEntry = TakeEntry(root, "assets");
        var textsEntry = TakeEntry(root, "texts");
        var resolver = new VariableResolver(ctx, options, Path.GetDirectoryName(Path.GetFullPath(filePath)) ?? "");
        resolver.ReadVariables(variablesNode);
        resolver.ReadProfiles(profilesNode, root);
        resolver.ReadNamedValues(root, assetsEntry?.Value, textsEntry?.Value);
        resolver.Expand(root);
        foreach (var entry in new[] { assetsEntry, textsEntry })
        {
            if (entry is { } e)
            {
                root.Add(e.Key, e.Value);
            }
        }
    }

    private static KeyValuePair<YamlNode, YamlNode>? TakeEntry(YamlMappingNode root, string key)
    {
        var entry = root.Children.FirstOrDefault(kv => kv.Key is YamlScalarNode { Value: { } k } && k == key);
        if (entry.Key is null)
        {
            return null;
        }

        root.Children.Remove(entry.Key);
        return entry;
    }

    private static YamlNode? Take(YamlMappingNode root, string key)
    {
        var entry = root.Children.FirstOrDefault(kv => kv.Key is YamlScalarNode { Value: { } k } && k == key);
        if (entry.Key is null)
        {
            return null;
        }

        root.Children.Remove(entry.Key);
        return entry.Value;
    }

    private sealed class VariableResolver(ParseContext ctx, ParseOptions options, string directory)
    {
        private readonly Dictionary<string, (string Value, YamlNode? Node)> _defs = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string?> _resolved = new(StringComparer.Ordinal);
        private readonly HashSet<string> _resolving = new(StringComparer.Ordinal);
        private readonly Lazy<GitInfo> _git = new(() => new GitInfo(directory));
        private readonly Dictionary<string, AssetSpec> _assets = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TextSpec> _texts = new(StringComparer.Ordinal);
        private YamlMappingNode? _root;
        private string? _defaultCulture;
        private bool _inAssets;
        private bool _inTexts;
        private bool _keepText;

        public void ReadVariables(YamlNode? node)
        {
            if (node is null)
            {
                return;
            }

            foreach (var (name, value) in ReadMap(node, "variables"))
            {
                _defs[name] = value;
            }
        }

        public void ReadProfiles(YamlNode? node, YamlMappingNode root)
        {
            var profile = options.Profile;
            Dictionary<string, (string, YamlNode?)>? selected = null;
            var known = new List<string>();
            if (node is YamlMappingNode profiles)
            {
                foreach (var (k, v) in profiles.Children)
                {
                    if (k is not YamlScalarNode { Value: { Length: > 0 } profileName })
                    {
                        ctx.Error(ParseCodes.InvalidVariableDefinition, "Profile names in 'profiles' must be plain text.", k);
                        continue;
                    }

                    known.Add(profileName);
                    var values = v is YamlScalarNode { Value: null or "" } ? [] : ReadMap(v, $"profiles.{profileName}");
                    if (profile is not null && profileName == profile)
                    {
                        selected = values.ToDictionary(x => x.Name, x => x.Value);
                    }
                }
            }
            else if (node is not null)
            {
                ctx.Error(ParseCodes.InvalidVariableDefinition, "'profiles' must be a mapping of profile name to variable values.", node);
            }

            if (profile is not null && selected is null)
            {
                var list = known.Count == 0 ? "This file declares no profiles." : $"Declared profiles: {string.Join(", ", known)}.";
                ctx.Add(ParseCodes.UnknownProfile, Severity.Error, $"Unknown profile '{profile}'. {list}", (node ?? root).Start);
            }

            foreach (var (name, value) in selected ?? [])
            {
                _defs[name] = value;
            }

            foreach (var (name, value) in options.Variables ?? new Dictionary<string, string>())
            {
                _defs[name] = (value, null);
            }
        }

        private List<(string Name, (string Value, YamlNode? Node) Value)> ReadMap(YamlNode node, string where)
        {
            var list = new List<(string, (string, YamlNode?))>();
            if (node is not YamlMappingNode map)
            {
                ctx.Error(ParseCodes.InvalidVariableDefinition, $"'{where}' must be a mapping of name to text value.", node);
                return list;
            }

            foreach (var (k, v) in map.Children)
            {
                if (k is not YamlScalarNode { Value: { } name } || !IsValidVariableName(name))
                {
                    var shown = (k as YamlScalarNode)?.Value ?? "";
                    ctx.Error(ParseCodes.InvalidVariableDefinition,
                        $"'{shown}' is not a valid variable name in '{where}'. Use letters, digits, '_', '-' and '.', starting with a letter or '_'. The names git.* and env:* are built in.", k);
                    continue;
                }

                if (v is not YamlScalarNode scalar)
                {
                    ctx.Error(ParseCodes.InvalidVariableDefinition, $"The value of '{where}.{name}' must be text.", v);
                    continue;
                }

                list.Add((name, (scalar.Value ?? "", scalar)));
            }

            return list;
        }

        // Texts of these keys inside the modern UI screens (pages, ui.screens, features) keep their ${text:key} references:
        // the installer UI resolves them in the language chosen at run time. Everywhere else a reference is replaced at build time
        // by the text of the default language.
        private static readonly HashSet<string> RuntimeTextKeys = new(["title", "description", "text", "label", "hint", "group", "link", "copy"], StringComparer.Ordinal);

        /// <summary>Expands the section values of <c>assets</c> and <c>texts</c> first (they cannot refer to each other) and remembers their definitions.</summary>
        public void ReadNamedValues(YamlMappingNode root, YamlNode? assets, YamlNode? texts)
        {
            _root = root;
            if (assets is not null)
            {
                _inAssets = true;
                Walk(assets, "assets", null);
                _inAssets = false;
                foreach (var spec in ReadAssets(new ParseContext(ctx.File), assets, null))
                {
                    _assets[spec.Name] = spec;
                }
            }

            if (texts is not null)
            {
                _inTexts = true;
                Walk(texts, "texts", null);
                _inTexts = false;
                foreach (var spec in ReadTexts(new ParseContext(ctx.File), texts))
                {
                    _texts[spec.Name] = spec;
                }
            }
        }

        public void Expand(YamlNode node) => Walk(node, "", null);

        private void Walk(YamlNode node, string path, string? key)
        {
            switch (node)
            {
                case YamlScalarNode scalar when scalar.Value is { } text && text.Contains("${", StringComparison.Ordinal):
                    _keepText = key is not null && ((RuntimeTextKeys.Contains(key) && IsRuntimeTextPath(path)) || IsCheckOrStepText(key, path));
                    var bundled = key is "open" or "run" or "rollback" && NamedReferences.IsSingleAssetReference(text);
                    scalar.Value = ExpandText(text, scalar);
                    if (bundled)
                    {
                        ctx.BundledOpens.Add(scalar);
                    }

                    _keepText = false;
                    break;
                case YamlMappingNode map:
                    foreach (var (k, value) in map.Children)
                    {
                        var childKey = (k as YamlScalarNode)?.Value ?? "";
                        Walk(value, path.Length == 0 ? childKey : path + "/" + childKey, childKey);
                    }

                    break;
                case YamlSequenceNode seq:
                    foreach (var item in seq.Children)
                    {
                        Walk(item, path, key);
                    }

                    break;
            }
        }

        // The message of a check and the status of a step keep their ${text:key}: the installer UI resolves them in the chosen language
        // (the install-start action and the MSI tables use the default language, written by the builder).
        private static bool IsCheckOrStepText(string key, string path) =>
            (key == "message" && (path == "checks/message" || path.EndsWith("/checks/message", StringComparison.Ordinal)))
            || (key == "status" && path == "steps/status");

        private static bool IsRuntimeTextPath(string path) =>
            path == "pages" || path.StartsWith("pages/", StringComparison.Ordinal)
            || path == "features" || path.StartsWith("features/", StringComparison.Ordinal)
            || path.StartsWith("ui/screens", StringComparison.Ordinal);

        private string DefaultCulture() => _defaultCulture ??= ComputeDefaultCulture();

        // The default language of the project, read from the unexpanded nodes the same way ApplyUiLanguages does: an explicit
        // product.language wins, else the first entry of ui.languages, else English.
        private string ComputeDefaultCulture()
        {
            var product = Child(_root, "product") as YamlMappingNode;
            if (Child(product, "language") is YamlScalarNode { Value: { } language } && !language.Contains("${", StringComparison.Ordinal)
                && UiLanguages.ParseLcid(language) is { } lcid && UiLanguages.Find(lcid) is { } own)
            {
                return own.Culture;
            }

            if (Child(Child(_root, "ui") as YamlMappingNode, "languages") is YamlSequenceNode { Children.Count: > 0 } list
                && list.Children[0] is YamlScalarNode { Value: { } first } && UiLanguages.Parse(first) is { } listed)
            {
                return listed.Culture;
            }

            return UiLanguages.Find(UiLanguages.English)!.Culture;
        }


        /// <summary>Replaces references in <paramref name="text"/>; on a problem reports it at <paramref name="at"/> and keeps the reference text.</summary>
        private string ExpandText(string text, YamlNode at)
        {
            var sb = new StringBuilder();
            var i = 0;
            while (i < text.Length)
            {
                if (string.CompareOrdinal(text, i, "$${", 0, 3) == 0)
                {
                    sb.Append("${");
                    i += 3;
                    continue;
                }

                if (string.CompareOrdinal(text, i, "${", 0, 2) != 0)
                {
                    sb.Append(text[i++]);
                    continue;
                }

                var end = text.IndexOf('}', i + 2);
                var name = end < 0 ? "" : text[(i + 2)..end].Trim();
                if (name.Length == 0)
                {
                    ctx.Error(ParseCodes.MalformedVariableReference,
                        "A '${' reference is not closed or has no name. Write ${name}, or $${ for a literal ${.", at);
                    sb.Append(text, i, end < 0 ? text.Length - i : end + 1 - i);
                    i = end < 0 ? text.Length : end + 1;
                    continue;
                }

                var value = Lookup(name, at);
                sb.Append(value ?? text[i..(end + 1)]);
                i = end + 1;
            }

            return sb.ToString();
        }

        private string? Lookup(string name, YamlNode at)
        {
            if (name.StartsWith("env:", StringComparison.OrdinalIgnoreCase))
            {
                var envName = name[4..];
                var env = (options.GetEnvironmentVariable ?? Environment.GetEnvironmentVariable)(envName);
                if (env is not null)
                {
                    return env;
                }

                if (options.Lenient)
                {
                    return "";
                }

                ctx.Error(ParseCodes.EnvironmentVariableNotSet, $"The environment variable '{envName}' used in '${{{name}}}' is not set.", at);
                return null;
            }

            foreach (var prefix in new[] { NamedReferences.AssetPrefix, NamedReferences.TextPrefix })
            {
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && name[prefix.Length..].Trim().Length == 0)
                {
                    ctx.Error(ParseCodes.MalformedVariableReference, $"The key in '${{{name}}}' is empty. Write ${{{prefix}key}} with the name of a declared {(prefix == NamedReferences.AssetPrefix ? "asset" : "text")}.", at);
                    return null;
                }
            }

            if (name.StartsWith(NamedReferences.AssetPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return LookupAsset(name[NamedReferences.AssetPrefix.Length..].Trim(), at);
            }

            if (name.StartsWith(NamedReferences.TextPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return LookupText(name[NamedReferences.TextPrefix.Length..].Trim(), at);
            }

            if (name.StartsWith("git.", StringComparison.OrdinalIgnoreCase))
            {
                return LookupGit(name, name[4..], at);
            }

            if (_resolved.TryGetValue(name, out var cached))
            {
                return cached;
            }

            if (!_defs.TryGetValue(name, out var def))
            {
                var hint = EditDistance.Closest(name, _defs.Keys.ToArray());
                var suggestion = hint is null ? "" : $" Did you mean '{hint}'?";
                ctx.Error(ParseCodes.UnknownVariable,
                    $"Unknown variable '{name}'.{suggestion} Declare it under 'variables', in the selected profile, or pass --var {name}=value.", at);
                return null;
            }

            if (!_resolving.Add(name))
            {
                ctx.Error(ParseCodes.CircularVariable, $"The variable '{name}' refers to itself through other variables.", at);
                return null;
            }

            var result = def.Value.Contains("${", StringComparison.Ordinal) ? ExpandText(def.Value, def.Node ?? at) : def.Value;
            _resolving.Remove(name);
            if (!def.Value.Contains("text:", StringComparison.OrdinalIgnoreCase))
            {
                _resolved[name] = result;
            }

            return result;
        }

        private string? LookupAsset(string name, YamlNode at)
        {
            if (_inAssets)
            {
                ctx.Error(NamedValueCodes.InvalidDefinition, "An asset path cannot refer to another asset.", at);
                return null;
            }

            if (!_assets.TryGetValue(name, out var asset))
            {
                var hint = EditDistance.Closest(name, _assets.Keys.ToArray());
                var suggestion = hint is null ? "" : $" Did you mean '{hint}'?";
                ctx.Error(NamedValueCodes.UnknownAsset, $"Unknown asset '{name}'.{suggestion} Declare it under 'assets': {name}: path/to/file.", at);
                return null;
            }

            return asset.Path;
        }

        /// <summary>The text of a key in the default language, or null to keep the reference (modern UI texts, resolved at run time, and problems).</summary>
        private string? LookupText(string key, YamlNode at)
        {
            if (_inAssets || _inTexts)
            {
                ctx.Error(NamedValueCodes.InvalidDefinition, _inTexts ? "A text cannot refer to another text." : "An asset path cannot refer to a text.", at);
                return null;
            }

            if (!_texts.TryGetValue(key, out var text))
            {
                var hint = EditDistance.Closest(key, _texts.Keys.ToArray());
                var suggestion = hint is null ? "" : $" Did you mean '{hint}'?";
                ctx.Error(NamedValueCodes.UnknownText, $"Unknown text '{key}'.{suggestion} Declare it under 'texts'.", at);
                return null;
            }

            ctx.UsedTextKeys.Add(key);
            return _keepText ? null : text.Resolve(DefaultCulture(), DefaultCulture());
        }

        private string? LookupGit(string full, string name, YamlNode at)
        {
            if (!GitInfo.IsKnown(name))
            {
                ctx.Error(ParseCodes.UnknownVariable,
                    $"Unknown variable '{full}'. Built-in Git variables: git.tag, git.version, git.commit, git.shortCommit, git.branch.", at);
                return null;
            }

            if (options.Lenient)
            {
                return name switch
                {
                    "tag" => "v0.0.0",
                    "version" => "0.0.0",
                    "commit" => new string('0', 40),
                    "shortCommit" => "0000000",
                    _ => "local",
                };
            }

            var (value, error) = _git.Value.Get(name);
            if (value is null)
            {
                ctx.Error(ParseCodes.GitUnavailable, $"The variable '${{{full}}}' needs Git: {error}.", at);
            }

            return value;
        }
    }
}
