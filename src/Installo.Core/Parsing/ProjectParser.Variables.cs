using System.Text;
using Installo.Core.Diagnostics;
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
        var resolver = new VariableResolver(ctx, options, Path.GetDirectoryName(Path.GetFullPath(filePath)) ?? "");
        resolver.ReadVariables(variablesNode);
        resolver.ReadProfiles(profilesNode, root);
        resolver.Expand(root);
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

        public void Expand(YamlNode node)
        {
            switch (node)
            {
                case YamlScalarNode scalar when scalar.Value is { } text && text.Contains("${", StringComparison.Ordinal):
                    scalar.Value = ExpandText(text, scalar);
                    break;
                case YamlMappingNode map:
                    foreach (var value in map.Children.Values)
                    {
                        Expand(value);
                    }

                    break;
                case YamlSequenceNode seq:
                    foreach (var item in seq.Children)
                    {
                        Expand(item);
                    }

                    break;
            }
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
            _resolved[name] = result;
            return result;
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
