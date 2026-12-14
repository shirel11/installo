using System.Text.RegularExpressions;
using Installo.Core.Diagnostics;

namespace Installo.Core.Import.Inno;

/// <summary>One line of the script after preprocessing, with its line number in the original file.</summary>
internal sealed record InnoLine(int Number, string Text);

/// <summary>
/// A small subset of the Inno Setup preprocessor: <c>#define</c> and <c>#undef</c> with plain values, <c>{#Name}</c> substitution
/// and <c>#ifdef</c>, <c>#ifndef</c>, <c>#else</c>, <c>#endif</c>. Everything else is reported and skipped.
/// </summary>
internal sealed partial class InnoPreprocessor(IReadOnlyDictionary<string, string> defines, ImportLog log, string file)
{
    private readonly Dictionary<string, string> _defs = new(defines, StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _reported = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Variables used as <c>{#Name}</c> that were never defined, with the line of their first use.</summary>
    public Dictionary<string, int> Unresolved { get; } = new(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"\{#([^{}]*)\}")]
    private static partial Regex UsePattern();

    [GeneratedRegex(@"^#\s*(?<d>[A-Za-z]+)\s*(?<rest>.*)$")]
    private static partial Regex DirectivePattern();

    /// <summary>Processes the whole script.</summary>
    public List<InnoLine> Process(string text)
    {
        var result = new List<InnoLine>();
        var stack = new Stack<(bool Parent, bool Taken, bool Active)>();
        var active = true;
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var number = i + 1;
            var raw = lines[i];
            var trimmed = raw.TrimStart();
            if (trimmed.StartsWith('#') && DirectivePattern().Match(trimmed) is { Success: true } m)
            {
                // A trailing backslash continues a directive on the next line.
                var rest = m.Groups["rest"].Value.TrimEnd();
                while (rest.EndsWith('\\') && i + 1 < lines.Length)
                {
                    rest = rest[..^1] + " " + lines[++i].Trim();
                }

                Directive(m.Groups["d"].Value.ToLowerInvariant(), rest, number, stack, ref active);
                continue;
            }

            if (active)
            {
                result.Add(new InnoLine(number, Substitute(raw, number)));
            }
        }

        if (stack.Count > 0)
        {
            log.Add(ImportCodes.PreprocessorApproximated, Severity.Warning, "An #ifdef or #ifndef has no matching #endif.", new SourceLocation(file, lines.Length, 1));
        }

        return result;
    }

    private void Directive(string name, string rest, int line, Stack<(bool Parent, bool Taken, bool Active)> stack, ref bool active)
    {
        var where = new SourceLocation(file, line, 1);
        switch (name)
        {
            case "ifdef" or "ifndef":
                var defined = _defs.ContainsKey(rest.Trim());
                var take = active && (name == "ifdef" ? defined : !defined);
                stack.Push((active, take, take));
                active = take;
                return;
            case "else" when stack.Count > 0:
                var top = stack.Pop();
                var next = top.Parent && !top.Taken;
                stack.Push((top.Parent, top.Taken || next, next));
                active = next;
                return;
            case "endif" when stack.Count > 0:
                active = stack.Pop().Parent;
                return;
            case "if" or "elif" or "elseif":
                // Conditions are not evaluated: the first branch is taken.
                Report(name, line, $"The preprocessor condition '#{name} {rest}' is not evaluated. The first branch was taken; check the other branches.", where);
                if (name == "if")
                {
                    stack.Push((active, active, active));
                }
                else if (stack.Count > 0)
                {
                    var t = stack.Pop();
                    stack.Push((t.Parent, true, false));
                    active = false;
                }

                return;
        }

        if (!active)
        {
            return;
        }

        switch (name)
        {
            case "define":
                Define(rest, line);
                break;
            case "undef":
                _defs.Remove(rest.Trim());
                break;
            default:
                Report(name, line, $"The preprocessor directive '#{name}' is not supported and was skipped" + (name == "include" ? $" (it would read {rest.Trim()})." : "."), where);
                break;
        }
    }

    private void Define(string rest, int line)
    {
        var m = Regex.Match(rest, @"^(?<n>[A-Za-z_]\w*)\s*(?<v>.*)$");
        if (!m.Success)
        {
            return;
        }

        var value = Substitute(m.Groups["v"].Value.Trim(), line);
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
        {
            value = value[1..^1].Replace("\"\"", "\"");
        }
        else if (value.Length > 0 && !Regex.IsMatch(value, @"^[\w.\-]+$"))
        {
            Report("define-expression", line, $"#define {m.Groups["n"].Value} holds an expression that is not evaluated; uses of {{#{m.Groups["n"].Value}}} stay as written.", new SourceLocation(file, line, 1));
            return;
        }

        _defs[m.Groups["n"].Value] = value;
    }

    private string Substitute(string text, int line)
    {
        if (!text.Contains("{#", StringComparison.Ordinal))
        {
            return text;
        }

        return UsePattern().Replace(text, m =>
        {
            var name = m.Groups[1].Value.Trim();
            if (_defs.TryGetValue(name, out var value))
            {
                return value;
            }

            Unresolved.TryAdd(name, line);
            return m.Value;
        });
    }

    private void Report(string key, int line, string message, SourceLocation where)
    {
        if (_reported.Add(key))
        {
            log.Add(ImportCodes.PreprocessorApproximated, Severity.Warning, message, where);
            log.Unmapped("Preprocessor", message, "Replace the directive by plain text in the script or edit the YAML.", $"{Path.GetFileName(file)}:{line}", where);
        }
    }
}
