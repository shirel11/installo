namespace Installo.Core.Parsing;

/// <summary>A property name used in an MSI condition and where it starts (0-based, in the condition text).</summary>
/// <param name="Name">Property name as written.</param>
/// <param name="Position">0-based offset of the name in the condition.</param>
internal readonly record struct ConditionReference(string Name, int Position);

/// <summary>Outcome of reading an MSI condition.</summary>
/// <param name="Problem">The first syntax error with its 1-based position, or null when the condition is well formed.</param>
/// <param name="Properties">The properties the condition reads, in order of appearance (feature, component and environment references are not listed).</param>
internal sealed record ConditionAnalysis(string? Problem, IReadOnlyList<ConditionReference> Properties);

/// <summary>
/// Reads the condition language of Windows Installer (the text of a <c>when</c> or <c>condition</c>): property names, quoted text,
/// numbers, <c>%ENV</c>, <c>$Component</c>, <c>?Component</c>, <c>&amp;Feature</c> and <c>!Feature</c> references, the comparison operators
/// (<c>= &lt;&gt; &lt; &gt; &lt;= &gt;= &gt;&lt; &lt;&lt; &gt;&gt;</c>, each optionally with a leading <c>~</c> for case-insensitive) and the logical operators
/// NOT, AND, XOR, OR, EQV and IMP. It finds the first real syntax error and the properties that are read; it does not evaluate anything.
/// </summary>
internal static class MsiCondition
{
    private enum Kind { End, Name, Text, Number, Operator, Word, Open, Close, Reference }

    private readonly record struct Token(Kind Kind, string Text, int Start);

    private static readonly string[] Comparisons = ["<>", "<=", ">=", "><", "<<", ">>", "=", "<", ">"];
    private static readonly string[] Words = ["NOT", "AND", "OR", "XOR", "EQV", "IMP"];

    /// <summary>Reads <paramref name="text"/>. Never throws.</summary>
    public static ConditionAnalysis Analyze(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new ConditionAnalysis("it is empty", []);
        }

        var tokens = new List<Token>();
        if (Tokenize(text, tokens) is { } lexical)
        {
            return new ConditionAnalysis(lexical, []);
        }

        var parser = new Parser(text, tokens);
        var problem = parser.Parse();
        return new ConditionAnalysis(problem, parser.Properties);
    }

    private static string? Tokenize(string text, List<Token> tokens)
    {
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

            if (c == '"')
            {
                var end = text.IndexOf('"', i + 1);
                if (end < 0)
                {
                    return $"the quote at position {i + 1} is not closed";
                }

                tokens.Add(new Token(Kind.Text, text[(i + 1)..end], i));
                i = end + 1;
                continue;
            }

            if (c == '(')
            {
                tokens.Add(new Token(Kind.Open, "(", i++));
                continue;
            }

            if (c == ')')
            {
                tokens.Add(new Token(Kind.Close, ")", i++));
                continue;
            }

            var op = MatchOperator(text, i);
            if (op is not null)
            {
                tokens.Add(new Token(Kind.Operator, op, i));
                i += op.Length;
                continue;
            }

            if (c is '%' or '$' or '?' or '&' or '!')
            {
                var start = i++;
                var nameStart = i;
                while (i < text.Length && IsNameChar(text[i]))
                {
                    i++;
                }

                if (i == nameStart)
                {
                    return $"'{c}' at position {start + 1} must be followed by a name (%ENVIRONMENT, $Component, ?Component, &Feature or !Feature)";
                }

                tokens.Add(new Token(Kind.Reference, text[start..i], start));
                continue;
            }

            if (char.IsAsciiDigit(c) || (c == '-' && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1])))
            {
                var start = i++;
                while (i < text.Length && (char.IsAsciiDigit(text[i]) || text[i] == '.'))
                {
                    i++;
                }

                tokens.Add(new Token(Kind.Number, text[start..i], start));
                continue;
            }

            if (char.IsAsciiLetter(c) || c == '_')
            {
                var start = i;
                while (i < text.Length && IsNameChar(text[i]))
                {
                    i++;
                }

                var word = text[start..i];
                var isWord = Words.Contains(word, StringComparer.OrdinalIgnoreCase);
                tokens.Add(new Token(isWord ? Kind.Word : Kind.Name, word, start));
                continue;
            }

            return $"unexpected character '{c}' at position {i + 1}";
        }

        return null;
    }

    private static bool IsNameChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '.';

    private static string? MatchOperator(string text, int i)
    {
        var start = i;
        if (text[i] == '~')
        {
            i++;
        }

        foreach (var op in Comparisons)
        {
            if (string.CompareOrdinal(text, i, op, 0, op.Length) == 0)
            {
                return text[start..(i + op.Length)];
            }
        }

        return null;
    }

    private sealed class Parser(string text, List<Token> tokens)
    {
        private int _at;

        public List<ConditionReference> Properties { get; } = [];

        private Token Current => _at < tokens.Count ? tokens[_at] : new Token(Kind.End, "", text.Length);

        public string? Parse()
        {
            try
            {
                Logical(0);
                if (Current.Kind != Kind.End)
                {
                    return Describe(Current, "expected AND, OR or the end of the condition");
                }

                return null;
            }
            catch (SyntaxError e)
            {
                return e.Message;
            }
        }

        // Binary logical operators from the loosest (IMP) to the tightest (AND); NOT and comparisons bind tighter.
        private static readonly string[] Levels = ["IMP", "EQV", "OR", "XOR", "AND"];

        private void Logical(int level)
        {
            if (level == Levels.Length)
            {
                Not();
                return;
            }

            Logical(level + 1);
            while (Current.Kind == Kind.Word && string.Equals(Current.Text, Levels[level], StringComparison.OrdinalIgnoreCase))
            {
                _at++;
                Logical(level + 1);
            }
        }

        private void Not()
        {
            if (Current.Kind == Kind.Word && string.Equals(Current.Text, "NOT", StringComparison.OrdinalIgnoreCase))
            {
                _at++;
                Not();
                return;
            }

            Comparison();
        }

        private void Comparison()
        {
            Primary();
            if (Current.Kind == Kind.Operator)
            {
                _at++;
                Primary();
            }
        }

        private void Primary()
        {
            var t = Current;
            switch (t.Kind)
            {
                case Kind.Open:
                    _at++;
                    Logical(0);
                    if (Current.Kind != Kind.Close)
                    {
                        throw new SyntaxError(Current.Kind == Kind.End
                            ? $"the '(' at position {t.Start + 1} is not closed"
                            : Describe(Current, $"expected ')' to close the '(' at position {t.Start + 1}"));
                    }

                    _at++;
                    break;
                case Kind.Name:
                    Properties.Add(new ConditionReference(t.Text, t.Start));
                    _at++;
                    break;
                case Kind.Text:
                case Kind.Number:
                case Kind.Reference:
                    _at++;
                    break;
                case Kind.End:
                    throw new SyntaxError(_at == 0 ? "it is empty" : $"it ends at position {text.Length} where a value is expected (after '{tokens[_at - 1].Text}')");
                default:
                    throw new SyntaxError(Describe(t, "expected a property, a quoted text, a number or '('"));
            }
        }

        private static string Describe(Token t, string expected) =>
            t.Kind == Kind.End ? $"it ends too early ({expected})" : $"unexpected '{t.Text}' at position {t.Start + 1}: {expected}";
    }

    private sealed class SyntaxError(string message) : Exception(message);
}
