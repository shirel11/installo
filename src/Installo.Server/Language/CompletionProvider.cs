namespace Installo.Server.Language;

/// <summary>Answers <c>textDocument/completion</c>: keys valid at the cursor, enum values, feature ids and file paths.</summary>
internal static class CompletionProvider
{
    private const int KindProperty = 10;
    private const int KindEnumMember = 20;
    private const int KindFile = 17;
    private const int KindFolder = 19;
    private const int KindReference = 18;
    private const int MaxPathItems = 200;

    private static readonly HashSet<string> PathKeys = new(StringComparer.Ordinal)
    {
        "source", "target", "program", "file", "icon", "license", "logo", "baseline", "pfxFile",
    };

    /// <summary>Returns the completion items for the cursor position (an LSP <c>CompletionList</c>).</summary>
    /// <param name="document">The open document.</param>
    /// <param name="position">The cursor.</param>
    /// <param name="schema">The schema to read keys and values from.</param>
    /// <param name="yamlDirectory">Folder of the YAML file; relative paths are listed from here. May be null.</param>
    public static object Complete(TextDocument document, TextPosition position, SchemaIndex schema, string? yamlDirectory)
    {
        var items = new List<object>();
        var lineText = document.Line(position.Line);
        var prefix = lineText[..Math.Clamp(position.Character, 0, lineText.Length)];
        var scanner = new YamlScanner(document);
        var typed = YamlScanner.ParseLine(position.Line, prefix);

        // A line with only spaces (or nothing) parses to null: the key would start at the cursor.
        var dashCol = typed?.DashCol;
        var keyCol = typed?.KeyCol ?? prefix.Length;

        if (typed is { HasColon: true, Key: { } key })
        {
            var path = scanner.ContainerPath(position.Line, dashCol, keyCol);
            AddValues(items, key, typed, position, path, schema, scanner, yamlDirectory, prefix.EndsWith(':'));
        }
        else
        {
            AddKeys(items, typed, position, dashCol, keyCol, scanner, schema);
        }

        return new { isIncomplete = false, items };
    }

    private static void AddKeys(List<object> items, YamlLine? typed, TextPosition position, int? dashCol, int keyCol, YamlScanner scanner, SchemaIndex schema)
    {
        // Text already typed for the key, which the completion replaces.
        var typedKey = typed is { Key: null } ? typed.Value : "";
        var path = scanner.ContainerPath(position.Line, dashCol, keyCol);
        if (schema.Walk(path) is not { } container)
        {
            return;
        }

        // Directly under a sequence key (no dash yet): offer item keys that open a new item.
        var startsItem = dashCol is null && schema.IsArray(container) && schema.ItemSchema(container) is not null;
        var objectSchema = startsItem ? schema.ItemSchema(container)!.Value : container;
        var present = startsItem ? new HashSet<string>() : scanner.SiblingKeys(position.Line, keyCol);
        var range = Lsp.ToJson(new TextRange(new TextPosition(position.Line, keyCol), position));
        foreach (var property in schema.Properties(objectSchema))
        {
            if (present.Contains(property.Name))
            {
                continue;
            }

            var text = (startsItem ? "- " : "") + property.Name + ": ";
            items.Add(new
            {
                label = property.Name,
                kind = KindProperty,
                detail = schema.TypeName(property.Schema) + (property.Required ? " (required)" : ""),
                documentation = schema.Description(property.Schema) is { } d ? new { kind = "markdown", value = d } : null,
                sortText = (property.Required ? "0" : "1") + property.Name,
                filterText = typedKey.Length > 0 || startsItem ? property.Name : null,
                textEdit = new { range, newText = text },
            });
        }
    }

    private static void AddValues(
        List<object> items,
        string key,
        YamlLine typed,
        TextPosition position,
        List<PathSegment> path,
        SchemaIndex schema,
        YamlScanner scanner,
        string? yamlDirectory,
        bool needsSpace)
    {
        var lead = needsSpace ? " " : "";
        var valueStart = typed.ValueCol >= 0 ? typed.ValueCol : position.Character;
        var range = Lsp.ToJson(new TextRange(new TextPosition(position.Line, valueStart), position));
        var current = typed.ValueCol >= 0 ? typed.Value : "";

        if (key is "feature" or "features")
        {
            foreach (var id in FeatureIds(scanner))
            {
                items.Add(new { label = id, kind = KindReference, detail = "feature id", textEdit = new { range, newText = lead + id } });
            }

            return;
        }

        if (schema.Walk(path) is { } container && schema.PropertySchema(container, key) is { } property)
        {
            foreach (var value in schema.Values(property))
            {
                items.Add(new
                {
                    label = value.Value,
                    kind = KindEnumMember,
                    documentation = value.Description is { } d ? new { kind = "markdown", value = d } : null,
                    textEdit = new { range, newText = lead + value.Value },
                });
            }
        }

        if (PathKeys.Contains(key) && yamlDirectory is not null)
        {
            AddPaths(items, current, position, valueStart, yamlDirectory);
        }
    }

    private static IEnumerable<string> FeatureIds(YamlScanner scanner)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in scanner.Lines)
        {
            if (line.Key != "id" || line.Value.Length == 0)
            {
                continue;
            }

            var path = scanner.ContainerPath(line);
            if (path is [{ Key: "features" }, { IsItem: true }] && seen.Add(Unquote(line.Value)))
            {
                yield return Unquote(line.Value);
            }
        }
    }

    private static void AddPaths(List<object> items, string current, TextPosition position, int valueStart, string yamlDirectory)
    {
        var quote = current.Length > 0 && (current[0] == '"' || current[0] == '\'') ? current[0] : (char?)null;
        var text = quote is null ? current : current[1..];
        var slash = Math.Max(text.LastIndexOf('/'), text.LastIndexOf('\\'));
        var directoryPart = slash >= 0 ? text[..(slash + 1)] : "";
        var folder = Path.GetFullPath(Path.Combine(yamlDirectory, directoryPart.Replace('/', Path.DirectorySeparatorChar)));
        if (!Directory.Exists(folder))
        {
            return;
        }

        // The edit replaces only the part after the last slash.
        var editStart = valueStart + (quote is null ? 0 : 1) + directoryPart.Length;
        var range = Lsp.ToJson(new TextRange(new TextPosition(position.Line, editStart), position));
        var count = 0;
        try
        {
            foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos().OrderByDescending(e => e is DirectoryInfo).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (count++ >= MaxPathItems)
                {
                    break;
                }

                var isDirectory = entry is DirectoryInfo;
                var name = entry.Name + (isDirectory ? "/" : "");
                items.Add(new
                {
                    label = name,
                    kind = isDirectory ? KindFolder : KindFile,
                    filterText = name,
                    textEdit = new { range, newText = name },
                });
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // An unreadable folder just offers nothing.
        }
    }

    private static string Unquote(string value)
    {
        value = value.Trim();
        return value.Length >= 2 && (value[0] == '"' || value[0] == '\'') && value[^1] == value[0] ? value[1..^1] : value;
    }
}


