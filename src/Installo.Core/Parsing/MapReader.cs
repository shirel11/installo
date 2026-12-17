using System.Globalization;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

/// <summary>Collects diagnostics for one parse run.</summary>
internal sealed class ParseContext(string file)
{
    public List<Diagnostic> Diagnostics { get; } = [];

    /// <summary>Path of the YAML file being read (used to resolve images next to it).</summary>
    public string File { get; } = file;

    /// <summary>Keys of the <c>texts</c> that a <c>${text:key}</c> reference uses (filled while the variables are expanded).</summary>
    public HashSet<string> UsedTextKeys { get; } = new(StringComparer.Ordinal);

    /// <summary>The <c>goto</c> targets of footer buttons, checked once all pages are read (see <c>ProjectParser.CheckButtonTargets</c>).</summary>
    public List<(string Target, YamlNode Node)> ButtonGotos { get; } = [];

    /// <summary>The properties that screen action rules write with <c>set</c>: they count as defined for the conditions that read them.</summary>
    public HashSet<string> SetProperties { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The <c>open</c> values that were written as exactly one <c>${asset:Name}</c> reference (filled while the variables are expanded, by node identity).
    /// Such a value means "open this file, carried inside the installer"; see <c>docs/ui-blocks.md</c>, "Open a bundled file".
    /// </summary>
    public HashSet<YamlNode> BundledOpens { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>Where the model objects were written, handed to the project so the builder can report exact locations.</summary>
    public SourceMap Locations { get; } = new();

    /// <summary>The conditions found while reading (text and the YAML value), checked for undefined properties once the whole project is read.</summary>
    public List<(string Text, YamlNode Node)> Conditions { get; } = [];

    /// <summary>Ids of the checks read so far (they must be unique across the whole file).</summary>
    public HashSet<string> CheckIds { get; } = new(StringComparer.Ordinal);

    /// <summary>Remembers where <paramref name="model"/> was written and returns it.</summary>
    public T At<T>(T model, YamlNode node) where T : class
    {
        Locations.Add(model, new SourceLocation(File, (int)node.Start.Line, (int)node.Start.Column));
        return model;
    }

    public void Add(string code, Severity severity, string message, Mark mark) =>
        Diagnostics.Add(new Diagnostic(code, severity, message, new SourceLocation(File, (int)mark.Line, (int)mark.Column)));

    public void Error(string code, string message, YamlNode node) => Add(code, Severity.Error, message, node.Start);

    public void Warning(string code, string message, YamlNode node) => Add(code, Severity.Warning, message, node.Start);
}

/// <summary>Typed, diagnostic-reporting access to the keys of one YAML mapping.</summary>
internal sealed class MapReader
{
    private readonly ParseContext _ctx;
    private readonly Dictionary<string, (YamlNode Key, YamlNode Value)> _entries = [];

    public MapReader(ParseContext ctx, YamlMappingNode node, string path, params string[] allowed)
    {
        _ctx = ctx;
        Node = node;
        Path = path;
        foreach (var (k, v) in node.Children)
        {
            if (k is not YamlScalarNode { Value: { } key })
            {
                ctx.Error(ParseCodes.WrongType, $"Keys in {Where} must be plain text.", k);
                continue;
            }

            if (key == "$schema" && path.Length == 0)
            {
                continue;
            }

            if (!allowed.Contains(key))
            {
                var hint = EditDistance.Closest(key, allowed);
                var suggestion = hint is null ? "" : $" Did you mean '{hint}'?";
                ctx.Error(ParseCodes.UnknownKey, $"Unknown key '{key}' in {Where}.{suggestion} Valid keys: {string.Join(", ", allowed)}.", k);
                continue;
            }

            _entries[key] = (k, v);
        }
    }

    public YamlMappingNode Node { get; }

    public string Path { get; }

    private string Where => Path.Length == 0 ? "the top level" : $"'{Path}'";

    private string Full(string key) => Path.Length == 0 ? key : $"{Path}.{key}";

    public YamlNode? Get(string key) => _entries.TryGetValue(key, out var e) ? e.Value : null;

    public void Missing(string key) =>
        _ctx.Error(ParseCodes.MissingField, $"Missing required field '{Full(key)}'.", Node);

    /// <summary>Reads text. Empty counts as absent unless <paramref name="allowEmpty"/>. Reports a missing required field.</summary>
    public string? String(string key, bool required = false, bool allowEmpty = false)
    {
        var node = Get(key);
        if (node is null)
        {
            if (required)
            {
                Missing(key);
            }

            return null;
        }

        var text = Scalar(node, key);
        if (text is null)
        {
            return null;
        }

        if (text.Length == 0 && !allowEmpty)
        {
            if (required)
            {
                _ctx.Error(ParseCodes.MissingField, $"Required field '{Full(key)}' is empty.", node);
            }

            return null;
        }

        return text;
    }

    public bool Bool(string key, bool defaultValue)
    {
        var node = Get(key);
        if (node is null)
        {
            return defaultValue;
        }

        var text = Scalar(node, key);
        if (text is null)
        {
            return defaultValue;
        }

        if (bool.TryParse(text, out var value))
        {
            return value;
        }

        _ctx.Error(ParseCodes.WrongType, $"'{Full(key)}' must be true or false, not '{text}'.", node);
        return defaultValue;
    }

    public int Int(string key, int defaultValue)
    {
        var node = Get(key);
        if (node is null)
        {
            return defaultValue;
        }

        var text = Scalar(node, key);
        if (text is null)
        {
            return defaultValue;
        }

        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
        {
            return value;
        }

        _ctx.Error(ParseCodes.WrongType, $"'{Full(key)}' must be a whole number, not '{text}'.", node);
        return defaultValue;
    }

    public T Enum<T>(string key, T defaultValue) where T : struct, Enum
    {
        var node = Get(key);
        if (node is null)
        {
            return defaultValue;
        }

        var text = Scalar(node, key);
        if (text is null)
        {
            return defaultValue;
        }

        if (Enum<T>(text, out var value))
        {
            return value;
        }

        var valid = string.Join(", ", System.Enum.GetValues<T>().Select(Display));
        _ctx.Error(ParseCodes.InvalidEnum, $"Invalid value '{text}' for '{Full(key)}'. Valid values: {valid}.", node);
        return defaultValue;
    }

    public YamlSequenceNode? Seq(string key)
    {
        var node = Get(key);
        if (node is null)
        {
            return null;
        }

        if (node is YamlSequenceNode seq)
        {
            return seq;
        }

        _ctx.Error(ParseCodes.WrongType, $"'{Full(key)}' must be a list.", node);
        return null;
    }

    public YamlMappingNode? Map(string key)
    {
        var node = Get(key);
        if (node is null)
        {
            return null;
        }

        if (node is YamlMappingNode map)
        {
            return map;
        }

        _ctx.Error(ParseCodes.WrongType, $"'{Full(key)}' must be a mapping (key: value pairs).", node);
        return null;
    }

    /// <summary>A list of text values; a single text value is accepted as a one-item list.</summary>
    public IReadOnlyList<string> StringList(string key)
    {
        var node = Get(key);
        if (node is null)
        {
            return [];
        }

        if (node is YamlScalarNode)
        {
            var one = Scalar(node, key);
            return one is { Length: > 0 } ? [one] : [];
        }

        if (node is not YamlSequenceNode seq)
        {
            _ctx.Error(ParseCodes.WrongType, $"'{Full(key)}' must be a list of text values.", node);
            return [];
        }

        var items = new List<string>();
        foreach (var child in seq.Children)
        {
            if (Scalar(child, key) is { Length: > 0 } text)
            {
                items.Add(text);
            }
        }

        return items;
    }

    public YamlNode? ValueNode(string key) => Get(key);

    public static bool Enum<T>(string text, out T value) where T : struct, Enum
    {
        foreach (var candidate in System.Enum.GetValues<T>())
        {
            if (string.Equals(candidate.ToString(), text, StringComparison.OrdinalIgnoreCase))
            {
                value = candidate;
                return true;
            }
        }

        value = default;
        return false;
    }

    /// <summary>Enum name in camelCase (hive names in upper case), the spelling used in YAML.</summary>
    public static string Display<T>(T value) where T : struct, Enum
    {
        var name = value.ToString();
        return value is Model.RegistryRoot ? name.ToUpperInvariant() : char.ToLowerInvariant(name[0]) + name[1..];
    }

    private string? Scalar(YamlNode node, string key)
    {
        if (node is YamlScalarNode scalar)
        {
            return scalar.Value ?? "";
        }

        _ctx.Error(ParseCodes.WrongType, $"'{Full(key)}' must be a single text value.", node);
        return null;
    }
}
