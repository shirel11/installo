using System.Text;
using System.Text.RegularExpressions;
using Installo.Core.Diagnostics;

namespace Installo.Core.Import.Wix;

/// <summary>
/// A small, independent implementation of the WiX preprocessor features that matter for an import: <c>&lt;?define?&gt;</c>,
/// <c>&lt;?include?&gt;</c>, simple <c>&lt;?if?&gt;</c> blocks and <c>$(var.Name)</c> substitution. Line numbers of the main file are preserved:
/// removed instructions leave their line breaks behind and included files are inlined on one line.
/// </summary>
internal sealed partial class WixPreprocessor(IDictionary<string, string> defines, ImportLog log)
{
    private const int MaxIncludeDepth = 16;

    [GeneratedRegex(@"<\?(?<name>define|undef|include|ifdef|ifndef|if|elseif|else|endif|error|warning|foreach|endforeach)\b(?<body>.*?)\?>", RegexOptions.Singleline)]
    private static partial Regex InstructionPattern();

    [GeneratedRegex(@"\$\((?<kind>var|env|sys|wix|loc)\.(?<name>[^)]+)\)")]
    private static partial Regex VariablePattern();

    [GeneratedRegex(@"^\s*(?<name>[\w.]+)\s*=\s*(?:""(?<q>[^""]*)""|(?<u>\S+))\s*$", RegexOptions.Singleline)]
    private static partial Regex DefinePattern();

    /// <summary>Variables (<c>$(var.Name)</c>) that were not defined, with the first location where they were used.</summary>
    public Dictionary<string, SourceLocation> Unresolved { get; } = new(StringComparer.Ordinal);

    /// <summary>Runs the preprocessor over one file and returns well-formed XML text.</summary>
    public string Process(string text, string filePath) => Process(text, filePath, 0);

    private string Process(string text, string filePath, int depth)
    {
        var output = new StringBuilder(text.Length);
        // Each frame: (parentActive, branchTaken, active).
        var stack = new Stack<(bool Parent, bool Taken, bool Active)>();
        var active = true;
        var position = 0;
        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath)) ?? "";

        foreach (Match match in InstructionPattern().Matches(text))
        {
            AppendText(output, text[position..match.Index], active, filePath, text, position);
            position = match.Index + match.Length;
            var line = LineOf(text, match.Index);
            var name = match.Groups["name"].Value;
            var body = Substitute(match.Groups["body"].Value.Trim(), filePath, line, report: active);
            var newlines = match.Value.Count(c => c == '\n');

            switch (name)
            {
                case "define" when active:
                    ApplyDefine(body, filePath, line);
                    break;
                case "undef" when active:
                    defines.Remove(body.Trim());
                    break;
                case "include" when active:
                    output.Append(ReadInclude(body, directory, filePath, line, depth));
                    break;
                case "ifdef" or "ifndef" or "if":
                {
                    var value = active && name switch
                    {
                        "ifdef" => defines.ContainsKey(body),
                        "ifndef" => !defines.ContainsKey(body),
                        _ => Evaluate(body, filePath, line),
                    };
                    stack.Push((active, active && value, active && value));
                    active = active && value;
                    break;
                }

                case "elseif" or "else" when stack.Count > 0:
                {
                    var (parent, taken, _) = stack.Pop();
                    var value = parent && !taken && (name == "else" || Evaluate(body, filePath, line));
                    stack.Push((parent, taken || value, value));
                    active = value;
                    break;
                }

                case "endif" when stack.Count > 0:
                    active = stack.Pop().Parent;
                    break;
                case "foreach" when active:
                    log.Add(ImportCodes.PreprocessorApproximated, Severity.Warning,
                        "<?foreach?> is not expanded; its content is kept once.", new SourceLocation(filePath, line, 1));
                    break;
            }

            output.Append('\n', newlines);
        }

        AppendText(output, text[position..], active, filePath, text, position);
        return output.ToString();
    }

    private void AppendText(StringBuilder output, string segment, bool active, string filePath, string fullText, int offset)
    {
        if (active)
        {
            output.Append(Substitute(segment, filePath, LineOf(fullText, offset), report: true));
        }
        else
        {
            output.Append('\n', segment.Count(c => c == '\n'));
        }
    }

    private static int LineOf(string text, int index)
    {
        var line = 1;
        for (var i = 0; i < index && i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }

    private void ApplyDefine(string body, string filePath, int line)
    {
        var match = DefinePattern().Match(body);
        if (match.Success)
        {
            defines[match.Groups["name"].Value] = match.Groups["q"].Success ? match.Groups["q"].Value : match.Groups["u"].Value;
        }
        else if (Regex.IsMatch(body, @"^[\w.]+$"))
        {
            defines[body] = "";
        }
        else
        {
            log.Add(ImportCodes.PreprocessorApproximated, Severity.Warning, $"<?define {body}?> could not be read and was ignored.", new SourceLocation(filePath, line, 1));
        }
    }

    private string ReadInclude(string body, string directory, string filePath, int line, int depth)
    {
        var name = body.Trim().Trim('"');
        var location = new SourceLocation(filePath, line, 1);
        if (depth >= MaxIncludeDepth)
        {
            log.Add(ImportCodes.PreprocessorApproximated, Severity.Warning, $"<?include {name}?> nests too deeply and was skipped.", location);
            return "";
        }

        var path = Path.IsPathRooted(name) ? name : Path.Combine(directory, name.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path))
        {
            log.Add(ImportCodes.PreprocessorApproximated, Severity.Warning, $"The include file '{name}' was not found; its content is missing from the import.", location);
            return "";
        }

        var content = Process(File.ReadAllText(path), path, depth + 1);
        content = Regex.Replace(content, @"^\s*<\?xml[^>]*\?>", "");
        content = Regex.Replace(content, @"<Include\b[^>]*>", "");
        content = Regex.Replace(content, @"</Include\s*>", "");
        return Regex.Replace(content, @"\r?\n", " ");
    }

    /// <summary>Replaces <c>$(var.Name)</c> with its defined value; unknown variables stay as written.</summary>
    public string Substitute(string text, string filePath, int line, bool report)
    {
        if (!text.Contains("$(", StringComparison.Ordinal))
        {
            return text;
        }

        // A define can refer to other defines, so substitute until nothing changes (bounded).
        for (var pass = 0; pass < 8; pass++)
        {
            var changed = false;
            text = VariablePattern().Replace(text, m =>
            {
                if (m.Groups["kind"].Value == "var" && defines.TryGetValue(m.Groups["name"].Value, out var value))
                {
                    changed = true;
                    return value;
                }

                if (report)
                {
                    var key = m.Groups["kind"].Value + "." + m.Groups["name"].Value;
                    if (!Unresolved.ContainsKey(key))
                    {
                        Unresolved[key] = new SourceLocation(filePath, line, 1);
                    }
                }

                return m.Value;
            });
            if (!changed)
            {
                break;
            }
        }

        return text;
    }

    // Supports: defined(X), not, and, or, and comparisons with =, !=, ~= (case-insensitive). Anything else takes the branch and warns.
    private bool Evaluate(string expression, string filePath, int line)
    {
        try
        {
            return EvaluateOr(expression.Trim());
        }
        catch (FormatException)
        {
            log.Add(ImportCodes.PreprocessorApproximated, Severity.Warning,
                $"The condition <?if {expression}?> could not be evaluated; its branch was imported as if it were true.", new SourceLocation(filePath, line, 1));
            return true;
        }
    }

    private bool EvaluateOr(string text)
    {
        var parts = Regex.Split(text, @"\s+or\s+", RegexOptions.IgnoreCase);
        return parts.Any(p => EvaluateAnd(p.Trim()));
    }

    private bool EvaluateAnd(string text)
    {
        var parts = Regex.Split(text, @"\s+and\s+", RegexOptions.IgnoreCase);
        return parts.All(p => EvaluateTerm(p.Trim()));
    }

    private bool EvaluateTerm(string term)
    {
        term = term.Trim();
        while (term.Length > 2 && term[0] == '(' && term[^1] == ')' && Balanced(term[1..^1]))
        {
            term = term[1..^1].Trim();
        }

        var negated = false;
        if (Regex.IsMatch(term, @"^(not|!)\s*", RegexOptions.IgnoreCase) && !term.StartsWith("!=", StringComparison.Ordinal))
        {
            negated = true;
            term = Regex.Replace(term, @"^(not|!)\s*", "", RegexOptions.IgnoreCase).Trim();
        }

        bool value;
        var defined = Regex.Match(term, @"^defined\s*\(\s*(?<n>[\w.]+)\s*\)$", RegexOptions.IgnoreCase);
        var comparison = Regex.Match(term, @"^(?<l>.*?)\s*(?<op>!=|~=|=)\s*(?<r>.*)$");
        if (defined.Success)
        {
            value = defines.ContainsKey(defined.Groups["n"].Value);
        }
        else if (comparison.Success)
        {
            var left = Unquote(comparison.Groups["l"].Value);
            var right = Unquote(comparison.Groups["r"].Value);
            if (left.Contains("$(", StringComparison.Ordinal) || right.Contains("$(", StringComparison.Ordinal))
            {
                throw new FormatException();
            }

            var op = comparison.Groups["op"].Value;
            var equal = string.Equals(left, right, op == "~=" ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
            value = op == "!=" ? !equal : equal;
        }
        else
        {
            var text = Unquote(term);
            if (text.Contains("$(", StringComparison.Ordinal))
            {
                throw new FormatException();
            }

            value = text.Length > 0 && text != "0" && !text.Equals("false", StringComparison.OrdinalIgnoreCase);
        }

        return negated ? !value : value;
    }

    private static bool Balanced(string text)
    {
        var depth = 0;
        foreach (var c in text)
        {
            depth += c == '(' ? 1 : c == ')' ? -1 : 0;
            if (depth < 0)
            {
                return false;
            }
        }

        return depth == 0;
    }

    private static string Unquote(string text) => text.Trim().Trim('"');
}
