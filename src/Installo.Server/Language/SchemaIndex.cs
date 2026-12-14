using System.Text.Json;

namespace Installo.Server.Language;

/// <summary>A property of a schema object.</summary>
/// <param name="Name">Property name.</param>
/// <param name="Schema">Its schema node (not yet dereferenced).</param>
/// <param name="Required">True when the parent lists it as required.</param>
internal sealed record SchemaProperty(string Name, JsonElement Schema, bool Required);

/// <summary>One allowed value of an enum property.</summary>
/// <param name="Value">The value text.</param>
/// <param name="Description">Description of this value, when the schema gives one.</param>
internal sealed record SchemaValue(string Value, string? Description);

/// <summary>Read access to <c>installo.schema.json</c> (embedded in this assembly) for hover and completion.</summary>
internal sealed class SchemaIndex
{
    private readonly JsonElement _root;

    /// <summary>Wraps a parsed schema document. The document must stay alive as long as the index.</summary>
    public SchemaIndex(JsonDocument document) => _root = document.RootElement;

    /// <summary>The schema that ships inside this assembly.</summary>
    public static SchemaIndex Embedded { get; } = LoadEmbedded();

    /// <summary>The root schema node.</summary>
    public JsonElement Root => _root;

    /// <summary>Follows <c>$ref</c> (local references only) until a concrete node is reached.</summary>
    public JsonElement Resolve(JsonElement node)
    {
        for (var guard = 0; guard < 16; guard++)
        {
            if (node.ValueKind == JsonValueKind.Object && node.TryGetProperty("$ref", out var r) && r.GetString() is { } pointer && pointer.StartsWith("#/", StringComparison.Ordinal))
            {
                var current = _root;
                foreach (var part in pointer[2..].Split('/'))
                {
                    if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(part, out current))
                    {
                        return node;
                    }
                }

                node = current;
                continue;
            }

            return node;
        }

        return node;
    }

    /// <summary>Walks from the root along <paramref name="path"/>; returns null when the path leaves the schema.</summary>
    public JsonElement? Walk(IEnumerable<PathSegment> path)
    {
        JsonElement current = _root;
        foreach (var segment in path)
        {
            var next = segment.IsItem ? ItemSchema(current) : PropertySchema(current, segment.Key!);
            if (next is not { } n)
            {
                return null;
            }

            current = n;
        }

        return current;
    }

    /// <summary>The schema of one property of an object schema (looks through <c>$ref</c> and <c>oneOf</c>).</summary>
    public JsonElement? PropertySchema(JsonElement objectSchema, string name)
    {
        foreach (var alternative in Alternatives(objectSchema))
        {
            if (alternative.TryGetProperty("properties", out var props) && props.TryGetProperty(name, out var found))
            {
                return found;
            }
        }

        foreach (var alternative in Alternatives(objectSchema))
        {
            if (alternative.TryGetProperty("additionalProperties", out var ap) && ap.ValueKind == JsonValueKind.Object)
            {
                return ap;
            }
        }

        return null;
    }

    /// <summary>The schema of the items of an array schema.</summary>
    public JsonElement? ItemSchema(JsonElement arraySchema)
    {
        foreach (var alternative in Alternatives(arraySchema))
        {
            if (alternative.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Object)
            {
                return items;
            }
        }

        return null;
    }

    /// <summary>
    /// The concrete schemas a node stands for: the node itself dereferenced, plus its <c>oneOf</c>/<c>anyOf</c> branches.
    /// The object branch comes first so that property lookups prefer it.
    /// </summary>
    public IEnumerable<JsonElement> Alternatives(JsonElement node)
    {
        var resolved = Resolve(node);
        yield return resolved;
        foreach (var keyword in new[] { "oneOf", "anyOf" })
        {
            if (resolved.ValueKind == JsonValueKind.Object && resolved.TryGetProperty(keyword, out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var branch in list.EnumerateArray())
                {
                    yield return Resolve(branch);
                }
            }
        }
    }

    /// <summary>All properties of an object schema (across its branches) in schema order.</summary>
    public IReadOnlyList<SchemaProperty> Properties(JsonElement objectSchema)
    {
        var result = new List<SchemaProperty>();
        foreach (var alternative in Alternatives(objectSchema))
        {
            if (!alternative.TryGetProperty("properties", out var props) || props.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var required = new HashSet<string>(StringComparer.Ordinal);
            if (alternative.TryGetProperty("required", out var req) && req.ValueKind == JsonValueKind.Array)
            {
                foreach (var r in req.EnumerateArray())
                {
                    if (r.GetString() is { } s)
                    {
                        required.Add(s);
                    }
                }
            }

            foreach (var p in props.EnumerateObject())
            {
                if (p.Name != "$schema" && result.All(x => x.Name != p.Name))
                {
                    result.Add(new SchemaProperty(p.Name, p.Value, required.Contains(p.Name)));
                }
            }
        }

        return result;
    }

    /// <summary>True when the schema (or a branch) describes an array.</summary>
    public bool IsArray(JsonElement schema) =>
        Alternatives(schema).Any(a => a.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() == "array");

    /// <summary>The description of a node: its own, or the one of the node it references.</summary>
    public string? Description(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Object && node.TryGetProperty("description", out var d) && d.GetString() is { Length: > 0 } own)
        {
            return own;
        }

        var resolved = Resolve(node);
        return resolved.ValueKind == JsonValueKind.Object && resolved.TryGetProperty("description", out var rd) ? rd.GetString() : null;
    }

    /// <summary>A short type name for display: string, integer, boolean, object, array or a union such as <c>string | array</c>.</summary>
    public string TypeName(JsonElement node)
    {
        var names = new List<string>();
        foreach (var alternative in Alternatives(node))
        {
            if (!alternative.TryGetProperty("type", out var t))
            {
                continue;
            }

            if (t.ValueKind == JsonValueKind.String && t.GetString() is { } one)
            {
                names.Add(one);
            }
            else if (t.ValueKind == JsonValueKind.Array)
            {
                names.AddRange(t.EnumerateArray().Select(x => x.GetString()).OfType<string>());
            }
        }

        if (names.Count == 0 && Values(node).Count > 0)
        {
            return "enum";
        }

        return names.Count == 0 ? "any" : string.Join(" | ", names.Distinct());
    }

    /// <summary>The default value of a property as text, or null.</summary>
    public string? Default(JsonElement node)
    {
        var resolved = Resolve(node);
        return resolved.ValueKind == JsonValueKind.Object && resolved.TryGetProperty("default", out var d) && d.ValueKind != JsonValueKind.Null
            ? d.ValueKind == JsonValueKind.String ? d.GetString() : d.GetRawText()
            : null;
    }

    /// <summary>
    /// Allowed values: <c>enum</c> entries (with texts from <c>x-enumDescriptions</c> when present), <c>const</c> branches
    /// with their descriptions, or true/false for a boolean.
    /// </summary>
    public IReadOnlyList<SchemaValue> Values(JsonElement node)
    {
        var values = new List<SchemaValue>();
        foreach (var alternative in Alternatives(node))
        {
            if (alternative.TryGetProperty("enum", out var en) && en.ValueKind == JsonValueKind.Array)
            {
                JsonElement descriptions = default;
                var has = alternative.TryGetProperty("x-enumDescriptions", out descriptions) && descriptions.ValueKind == JsonValueKind.Object;
                foreach (var item in en.EnumerateArray())
                {
                    var text = item.ValueKind == JsonValueKind.String ? item.GetString()! : item.GetRawText();
                    string? description = null;
                    if (has && descriptions.TryGetProperty(text, out var dv))
                    {
                        description = dv.GetString();
                    }

                    values.Add(new SchemaValue(text, description));
                }
            }
            else if (alternative.TryGetProperty("const", out var c) && c.ValueKind == JsonValueKind.String)
            {
                values.Add(new SchemaValue(c.GetString()!, alternative.TryGetProperty("description", out var cd) ? cd.GetString() : null));
            }
            else if (alternative.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() == "boolean")
            {
                values.Add(new SchemaValue("true", null));
                values.Add(new SchemaValue("false", null));
            }
        }

        return values;
    }

    private static SchemaIndex LoadEmbedded()
    {
        var assembly = typeof(SchemaIndex).Assembly;
        using var stream = assembly.GetManifestResourceStream("installo.schema.json")
            ?? throw new InvalidOperationException("The embedded installo.schema.json resource is missing.");
        return new SchemaIndex(JsonDocument.Parse(stream));
    }
}
