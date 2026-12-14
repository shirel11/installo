namespace Installo.Server.Language;

/// <summary>Builds the <c>textDocument/documentSymbol</c> outline: top level sections, with their items or fields below.</summary>
internal static class SymbolProvider
{
    private const int KindModule = 2;
    private const int KindProperty = 7;
    private const int KindField = 8;
    private const int KindArray = 18;
    private const int KindObject = 19;
    private const int MaxLevel = 1;

    private static readonly string[] NameKeys = ["name", "id", "displayName", "source", "target", "program", "file", "key", "location"];

    private sealed class Node
    {
        public required int Indent { get; init; }
        public required bool IsItem { get; init; }
        public required YamlLine Line { get; init; }
        public int EndLine { get; set; }
        public List<Node> Children { get; } = [];
        public string? Key => IsItem ? null : Line.Key;
    }

    /// <summary>Returns a hierarchical list of LSP <c>DocumentSymbol</c> objects.</summary>
    public static IReadOnlyList<object> Symbols(TextDocument document)
    {
        var roots = new List<Node>();
        var stack = new List<Node>();
        foreach (var line in new YamlScanner(document).Lines)
        {
            if (line.DashCol is { } dash)
            {
                while (stack.Count > 0 && (stack[^1].Indent > dash || (stack[^1].Indent == dash && stack[^1].IsItem)))
                {
                    stack.RemoveAt(stack.Count - 1);
                }

                Add(roots, stack, new Node { Indent = dash, IsItem = true, Line = line });
                if (line.Key is not null)
                {
                    Add(roots, stack, new Node { Indent = line.KeyCol, IsItem = false, Line = line });
                }
            }
            else
            {
                while (stack.Count > 0 && stack[^1].Indent >= line.KeyCol)
                {
                    stack.RemoveAt(stack.Count - 1);
                }

                if (line.Key is not null)
                {
                    Add(roots, stack, new Node { Indent = line.KeyCol, IsItem = false, Line = line });
                }
            }

            foreach (var open in stack)
            {
                open.EndLine = line.Index;
            }
        }

        return roots.Select(r => ToSymbol(r, document, 0)).ToList();
    }

    private static void Add(List<Node> roots, List<Node> stack, Node node)
    {
        node.EndLine = node.Line.Index;
        (stack.Count == 0 ? roots : stack[^1].Children).Add(node);
        stack.Add(node);
    }

    private static object ToSymbol(Node node, TextDocument document, int level)
    {
        var line = node.Line;
        var startCol = node.IsItem ? line.DashCol!.Value : line.KeyCol;
        var endLine = Math.Max(node.EndLine, line.Index);
        var range = new TextRange(new TextPosition(line.Index, startCol), new TextPosition(endLine, document.Line(endLine).TrimEnd().Length));
        string name;
        string? detail = null;
        int kind;
        if (node.IsItem)
        {
            name = ItemName(node);
            kind = KindObject;
        }
        else
        {
            name = node.Key!;
            var hasItems = node.Children.Any(c => c.IsItem);
            kind = level == 0 ? hasItems ? KindArray : node.Children.Count > 0 ? KindModule : KindProperty : KindField;
            if (line.Value.Length > 0)
            {
                detail = line.Value;
            }
        }

        var selectionEnd = node.IsItem ? Math.Min(startCol + 1, document.Line(line.Index).Length) : line.KeyCol + line.KeyLength;
        var selection = new TextRange(new TextPosition(line.Index, startCol), new TextPosition(line.Index, Math.Max(startCol, selectionEnd)));
        return new
        {
            name = name.Length == 0 ? "(item)" : name,
            detail,
            kind,
            range = Lsp.ToJson(range),
            selectionRange = Lsp.ToJson(selection),
            children = level < MaxLevel ? node.Children.Select(c => ToSymbol(c, document, level + 1)).ToList() : [],
        };
    }

    private static string ItemName(Node item)
    {
        foreach (var key in NameKeys)
        {
            var field = item.Children.FirstOrDefault(c => c.Key == key && c.Line.Value.Length > 0);
            if (field is not null)
            {
                return Unquote(field.Line.Value);
            }
        }

        return item.Line.Key is null && item.Line.Value.Length > 0 ? Unquote(item.Line.Value) : "(item)";
    }

    private static string Unquote(string value)
    {
        value = value.Trim();
        return value.Length >= 2 && (value[0] == '"' || value[0] == '\'') && value[^1] == value[0] ? value[1..^1] : value;
    }
}
