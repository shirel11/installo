using System.Text;

namespace Installo.Server.Language;

/// <summary>Answers <c>textDocument/hover</c> from the JSON schema.</summary>
internal static class HoverProvider
{
    /// <summary>Returns an LSP <c>Hover</c> object for the key or enum value under the cursor, or null.</summary>
    public static object? Hover(TextDocument document, TextPosition position, SchemaIndex schema)
    {
        var scanner = new YamlScanner(document);
        var line = scanner.LineAt(position.Line);
        if (line?.Key is null || !line.HasColon)
        {
            return null;
        }

        var path = scanner.ContainerPath(line);
        if (schema.Walk(path) is not { } container || schema.PropertySchema(container, line.Key) is not { } property)
        {
            return null;
        }

        var character = position.Character;
        var onKey = character >= line.KeyCol && character <= line.KeyCol + line.KeyLength;
        var onValue = line.ValueCol >= 0 && character >= line.ValueCol && character <= line.ValueCol + line.Value.Length;
        if (!onKey && !onValue)
        {
            return null;
        }

        var markdown = new StringBuilder();
        var dotted = string.Join('.', path.Where(p => !p.IsItem).Select(p => p.Key).Append(line.Key));
        markdown.Append("**`").Append(dotted).Append("`** (").Append(schema.TypeName(property)).AppendLine(")").AppendLine();
        if (schema.Description(property) is { } description)
        {
            markdown.AppendLine(description).AppendLine();
        }

        var values = schema.Values(property);
        if (onValue && !onKey)
        {
            var current = Unquote(line.Value);
            var match = values.FirstOrDefault(v => string.Equals(v.Value, current, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                markdown.Append("Value `").Append(match.Value).Append('`');
                if (match.Description is { } valueText)
                {
                    markdown.Append(": ").Append(valueText);
                }

                markdown.AppendLine().AppendLine();
            }
        }

        if (values.Count > 0 && values.Count <= 12)
        {
            markdown.Append("Allowed: ").AppendLine(string.Join(", ", values.Select(v => $"`{v.Value}`"))).AppendLine();
        }

        if (schema.Default(property) is { } def)
        {
            markdown.Append("Default: `").Append(def).AppendLine("`");
        }

        var range = onKey && !onValue
            ? new TextRange(new TextPosition(line.Index, line.KeyCol), new TextPosition(line.Index, line.KeyCol + line.KeyLength))
            : new TextRange(new TextPosition(line.Index, line.KeyCol), new TextPosition(line.Index, line.ValueCol >= 0 ? line.ValueCol + line.Value.Length : line.KeyCol + line.KeyLength));
        return new
        {
            contents = new { kind = "markdown", value = markdown.ToString().TrimEnd() },
            range = Lsp.ToJson(range),
        };
    }

    private static string Unquote(string value)
    {
        value = value.Trim();
        return value.Length >= 2 && (value[0] == '"' || value[0] == '\'') && value[^1] == value[0] ? value[1..^1] : value;
    }
}
