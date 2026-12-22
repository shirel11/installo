namespace Installo.Cli;

/// <summary>Minimal command line parser: options (flags or key/value) plus positional arguments.</summary>
internal sealed class ParsedArgs
{
    private readonly Dictionary<string, string?> _options = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _all = new(StringComparer.Ordinal);

    /// <summary>Positional arguments in order.</summary>
    public List<string> Positionals { get; } = [];

    /// <summary>Error message when parsing failed, otherwise null.</summary>
    public string? Error { get; private set; }

    /// <summary>True when the option (long name, for example <c>--force</c>) was given.</summary>
    public bool Has(string name) => _options.ContainsKey(name);

    /// <summary>Every value of a key/value option that was given more than once, in order.</summary>
    public IReadOnlyList<string> GetAll(string name) => _all.TryGetValue(name, out var list) ? list : [];

    /// <summary>Value of a key/value option, or null.</summary>
    public string? Get(string name) => _options.GetValueOrDefault(name);

    /// <summary>
    /// Parses <paramref name="args"/>. <paramref name="valueOptions"/> map every accepted spelling to the long name;
    /// <paramref name="flags"/> likewise for options without a value. A value option does not take another option as its
    /// value, and everything after <c>--</c> is positional.
    /// </summary>
    public static ParsedArgs Parse(
        IEnumerable<string> args,
        IReadOnlyDictionary<string, string> valueOptions,
        IReadOnlyDictionary<string, string> flags)
    {
        var result = new ParsedArgs();
        var list = args.ToList();
        for (var i = 0; i < list.Count && result.Error is null; i++)
        {
            var a = list[i];
            if (a == "--")
            {
                result.Positionals.AddRange(list.Skip(i + 1));
                break;
            }

            string? inline = null;
            var name = a;
            var eq = a.StartsWith("--", StringComparison.Ordinal) ? a.IndexOf('=') : -1;
            if (eq > 0)
            {
                name = a[..eq];
                inline = a[(eq + 1)..];
            }

            if (flags.TryGetValue(name, out var flag) && inline is null)
                result._options[flag] = null;
            else if (valueOptions.TryGetValue(name, out var key))
            {
                if (inline is null && i + 1 < list.Count && !IsOption(list[i + 1], key))
                    inline = list[++i];
                if (inline is null)
                    result.Error = $"Option {name} needs a value.";
                else
                {
                    result._options[key] = inline;
                    if (!result._all.TryGetValue(key, out var all))
                        result._all[key] = all = [];
                    all.Add(inline);
                }
            }
            else if (a.StartsWith('-') && a.Length > 1)
                result.Error = $"Unknown option {a}.";
            else
                result.Positionals.Add(a);
        }

        return result;

        // "--args" passes silent switches to another installer, so only the options known here are refused there.
        bool IsOption(string token, string key)
        {
            var eq = token.IndexOf('=');
            var bare = eq > 0 ? token[..eq] : token;
            return flags.ContainsKey(token) || valueOptions.ContainsKey(bare)
                || (key != "args" && token.StartsWith("--", StringComparison.Ordinal));
        }
    }
}
