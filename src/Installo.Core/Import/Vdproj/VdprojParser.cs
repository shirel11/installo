using System.Text;

namespace Installo.Core.Import.Vdproj;

/// <summary>One node of a .vdproj file: either <c>"Key" = "type:value"</c> or <c>"Name" { children }</c>.</summary>
internal sealed class VdNode(string name, int line)
{
    /// <summary>Key or block name (for entries this is <c>{GUID}:_ID</c>).</summary>
    public string Name { get; } = name;

    /// <summary>1-based line of the node.</summary>
    public int Line { get; } = line;

    /// <summary>Raw value of a <c>key = value</c> node, for example <c>8:text</c>; null for blocks.</summary>
    public string? RawValue { get; set; }

    /// <summary>Child nodes of a block.</summary>
    public List<VdNode> Children { get; } = [];

    /// <summary>The id after the last colon of an entry name (<c>{GUID}:_ID</c> gives <c>_ID</c>); the whole name when there is none.</summary>
    public string Id => Name.Contains(':', StringComparison.Ordinal) ? Name[(Name.LastIndexOf(':') + 1)..] : Name;

    /// <summary>First child block or value with this name (case-insensitive).</summary>
    public VdNode? Child(string name) => Children.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Value of a property child without its type prefix (<c>8:</c>, <c>3:</c>, <c>11:</c>); null when missing.</summary>
    public string? Str(string key) => Child(key) is { RawValue: { } raw } ? StripType(raw) : null;

    /// <summary>True when the property is <c>TRUE</c> or <c>1</c>.</summary>
    public bool Flag(string key) => Str(key) is { } v && (v.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || v == "1");

    /// <summary>Integer property, or the fallback.</summary>
    public int Int(string key, int fallback = -1) => int.TryParse(Str(key), out var n) ? n : fallback;

    /// <summary>All descendants, depth first.</summary>
    public IEnumerable<VdNode> Descendants()
    {
        foreach (var c in Children)
        {
            yield return c;
            foreach (var d in c.Descendants())
            {
                yield return d;
            }
        }
    }

    private static string StripType(string raw)
    {
        var i = raw.IndexOf(':', StringComparison.Ordinal);
        return i > 0 && raw[..i].All(char.IsDigit) ? raw[(i + 1)..] : raw;
    }
}

/// <summary>Reader for the text format of Visual Studio Installer Projects (.vdproj): quoted names, <c>=</c> and braces.</summary>
internal static class VdprojParser
{
    private enum Kind { Text, Open, Close, Equals, End }

    private readonly record struct Token(Kind Kind, string Text, int Line);

    /// <summary>Parses the file into a tree whose root is the <c>DeployProject</c> block. Throws <see cref="FormatException"/> with a line number on bad input.</summary>
    public static VdNode Parse(string text)
    {
        var tokens = Tokenize(text);
        var i = 0;
        var root = new VdNode("<file>", 1);
        ParseInto(root, tokens, ref i, top: true);
        return root.Children.FirstOrDefault(c => c.Name.Equals("DeployProject", StringComparison.OrdinalIgnoreCase))
            ?? throw new FormatException("There is no \"DeployProject\" block, so this is not a Visual Studio setup project.");
    }

    private static void ParseInto(VdNode parent, List<Token> tokens, ref int i, bool top)
    {
        while (true)
        {
            var t = tokens[i];
            if (t.Kind == Kind.End)
            {
                if (!top)
                {
                    throw new FormatException($"Line {t.Line}: the file ends before a closing brace.");
                }

                return;
            }

            if (t.Kind == Kind.Close)
            {
                if (top)
                {
                    throw new FormatException($"Line {t.Line}: unexpected closing brace.");
                }

                i++;
                return;
            }

            if (t.Kind != Kind.Text)
            {
                throw new FormatException($"Line {t.Line}: expected a quoted name.");
            }

            var node = new VdNode(t.Text, t.Line);
            parent.Children.Add(node);
            i++;
            var next = tokens[i];
            if (next.Kind == Kind.Equals)
            {
                i++;
                if (tokens[i].Kind != Kind.Text)
                {
                    throw new FormatException($"Line {tokens[i].Line}: expected a quoted value after '='.");
                }

                node.RawValue = tokens[i].Text;
                i++;
            }
            else if (next.Kind == Kind.Open)
            {
                i++;
                ParseInto(node, tokens, ref i, top: false);
            }
            else
            {
                throw new FormatException($"Line {next.Line}: expected '=' or '{{' after \"{t.Text}\".");
            }
        }
    }

    private static List<Token> Tokenize(string text)
    {
        var tokens = new List<Token>();
        var line = 1;
        for (var p = 0; p < text.Length; p++)
        {
            var c = text[p];
            switch (c)
            {
                case '\n':
                    line++;
                    break;
                case '{':
                    tokens.Add(new Token(Kind.Open, "{", line));
                    break;
                case '}':
                    tokens.Add(new Token(Kind.Close, "}", line));
                    break;
                case '=':
                    tokens.Add(new Token(Kind.Equals, "=", line));
                    break;
                case '"':
                    var sb = new StringBuilder();
                    var start = line;
                    p++;
                    while (p < text.Length && text[p] != '"')
                    {
                        if (text[p] == '\\' && p + 1 < text.Length && (text[p + 1] is '\\' or '"'))
                        {
                            p++;
                        }

                        if (text[p] == '\n')
                        {
                            line++;
                        }

                        sb.Append(text[p]);
                        p++;
                    }

                    if (p >= text.Length)
                    {
                        throw new FormatException($"Line {start}: a quoted string is not closed.");
                    }

                    tokens.Add(new Token(Kind.Text, sb.ToString(), start));
                    break;
                default:
                    if (!char.IsWhiteSpace(c) && c != '\uFEFF')
                    {
                        throw new FormatException($"Line {line}: unexpected character '{c}'.");
                    }

                    break;
            }
        }

        tokens.Add(new Token(Kind.End, "", line));
        return tokens;
    }
}
