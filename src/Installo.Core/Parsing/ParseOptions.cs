namespace Installo.Core.Parsing;

/// <summary>Settings for one parse run: the build profile, variable overrides and how Git and the environment are read.</summary>
public sealed record ParseOptions
{
    /// <summary>Name of the profile under <c>profiles</c> whose values override <c>variables</c>. Null for none.</summary>
    public string? Profile { get; init; }

    /// <summary>Variable values that win over the profile and <c>variables</c> (the <c>--var name=value</c> options).</summary>
    public IReadOnlyDictionary<string, string>? Variables { get; init; }

    /// <summary>
    /// Editor mode, used by the language server and Studio. Git is never run: <c>${git.*}</c> resolve to fixed placeholder values
    /// (for example version 0.0.0) and an unset <c>${env:NAME}</c> is empty, so a document does not show errors that only the
    /// real build can answer. Unknown variables are still errors.
    /// </summary>
    public bool Lenient { get; init; }

    /// <summary>Environment lookup for <c>${env:NAME}</c>; defaults to the process environment.</summary>
    public Func<string, string?>? GetEnvironmentVariable { get; init; }

    /// <summary>Options for editors: <see cref="Lenient"/> on.</summary>
    public static ParseOptions ForEditor { get; } = new() { Lenient = true };

    /// <summary>Splits <c>name=value</c> texts (the <c>--var</c> option) into a dictionary. Returns an error message for a malformed item.</summary>
    /// <param name="assignments">The <c>name=value</c> texts; a later one wins over an earlier one with the same name.</param>
    /// <param name="values">The parsed values.</param>
    /// <returns>Null when all items are valid, otherwise a message.</returns>
    public static string? TryParseAssignments(IEnumerable<string> assignments, out Dictionary<string, string> values)
    {
        values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in assignments)
        {
            var eq = item.IndexOf('=', StringComparison.Ordinal);
            if (eq < 1)
            {
                return "Each --var must look like name=value.";
            }

            var name = item[..eq].Trim();
            if (!ProjectParser.IsValidVariableName(name))
            {
                return $"'{name}' is not a valid variable name. Use letters, digits, '_', '-' and '.', starting with a letter or '_'.";
            }

            values[name] = item[(eq + 1)..];
        }

        return null;
    }
}
