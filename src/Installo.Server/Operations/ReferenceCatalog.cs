using Installo.Core.Build.Ui;
using Installo.Core.Model;
using Installo.Core.Parsing;
using YamlDotNet.RepresentationModel;

namespace Installo.Server.Operations;

/// <summary>One thing a field can refer to. <see cref="Insert"/> is the exact text to put in the field.</summary>
/// <param name="Name">Short name shown in a list (a variable name, a property name, a folder name).</param>
/// <param name="Insert">The exact text to insert, for example <c>${logo}</c> or <c>[INSTALLDIR]</c>.</param>
/// <param name="Kind">What it is: variable, asset, text, builtin, field, search, feature, service, account.</param>
/// <param name="Type">What the value is, for filtering: path, file, icon, image, text, property, account, feature, service.</param>
/// <param name="Description">A friendly explanation.</param>
/// <param name="Value">The value when it is known without installing (a variable value, a default-language text, an asset path).</param>
public sealed record ReferenceItem(string Name, string Insert, string Kind, string Type, string Description, string? Value = null)
{
    /// <summary>Page id, for the answer of a field.</summary>
    public string? Page { get; init; }

    /// <summary>Label of the field the end user sees.</summary>
    public string? Label { get; init; }
}

/// <summary>A titled list of references.</summary>
public sealed record ReferenceGroup(string Id, string Title, IReadOnlyList<ReferenceItem> Items);

/// <summary>Rules the editor should apply to names it lets the user type.</summary>
/// <param name="PropertyName">Regular expression of a valid field id (public property name), see <see cref="PropertyNameRules.Pattern"/>.</param>
public sealed record ReferenceRules(string PropertyName)
{
    /// <summary>Most characters a field id may have.</summary>
    public int PropertyNameMaxLength { get; init; } = PropertyNameRules.MaxLength;

    /// <summary>Names a field id cannot use.</summary>
    public IReadOnlyList<string> ReservedPropertyNames { get; init; } = [];
}

/// <summary>The result of <c>installo/references</c>.</summary>
public sealed record ReferenceCatalogResult(IReadOnlyList<ReferenceGroup> Groups, ReferenceRules Rules);

/// <summary>
/// Lists everything a field of the project can refer to. It reads the YAML tree and not the parsed model, so it keeps working
/// while the document has mistakes (the user is typing). Empty or invalid YAML gives only the built-in groups.
/// </summary>
public static class ReferenceCatalog
{
    private static readonly string[] BuiltInVariables = ["git.tag", "git.version", "git.commit", "git.shortCommit", "git.branch"];

    /// <summary>Builds the catalog for the YAML text.</summary>
    public static ReferenceCatalogResult Build(string yamlText)
    {
        var root = Load(yamlText);
        var groups = new List<ReferenceGroup>
        {
            new("variables", "Variables", Variables(root)),
            new("assets", "Files (assets)", Assets(root)),
            new("texts", "Translatable texts", Texts(root)),
            new("builtin", "Installer values", BuiltIn()),
            new("fields", "Answers from installer pages", Fields(root)),
            new("searches", "Software found by requirements", Searches(root)),
            new("features", "Features", Features(root)),
            new("services", "Services", Services(root)),
            new("accounts", "Accounts for permissions", Accounts(root)),
        };
        return new ReferenceCatalogResult(groups, new ReferenceRules(PropertyNameRules.Pattern) { ReservedPropertyNames = [.. PropertyNameRules.Reserved.Order(StringComparer.Ordinal)] });
    }

    private static YamlMappingNode? Load(string text)
    {
        try
        {
            if (YamlLimits.Check(text) is not null)
            {
                return null;
            }

            var stream = new YamlStream();
            stream.Load(new StringReader(text));
            return stream.Documents.Count > 0 ? stream.Documents[0].RootNode as YamlMappingNode : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private static YamlNode? Get(YamlNode? node, string key) =>
        node is YamlMappingNode map && map.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;

    private static string? Str(YamlNode? node) => (node as YamlScalarNode)?.Value;

    private static IEnumerable<YamlNode> Items(YamlNode? node) => node is YamlSequenceNode seq ? seq.Children : [];

    private static IEnumerable<(string Key, YamlNode Value)> Entries(YamlNode? node) =>
        node is YamlMappingNode map ? map.Children.Where(kv => kv.Key is YamlScalarNode { Value: { Length: > 0 } }).Select(kv => (((YamlScalarNode)kv.Key).Value!, kv.Value)) : [];

    private static IReadOnlyList<ReferenceItem> Variables(YamlMappingNode? root)
    {
        var items = new List<ReferenceItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, value) in Entries(Get(root, "variables")))
        {
            if (seen.Add(name))
            {
                items.Add(new ReferenceItem(name, "${" + name + "}", "variable", "text", "A variable of this project.", Str(value)));
            }
        }

        foreach (var (profile, values) in Entries(Get(root, "profiles")))
        {
            foreach (var (name, value) in Entries(values))
            {
                if (seen.Add(name))
                {
                    items.Add(new ReferenceItem(name, "${" + name + "}", "variable", "text", $"A variable set by the profile '{profile}'.", Str(value)));
                }
            }
        }

        items.AddRange(BuiltInVariables.Select(n => new ReferenceItem(n, "${" + n + "}", "variable", "text",
            n switch
            {
                "git.tag" => "The latest Git tag.",
                "git.version" => "The version of the latest Git tag.",
                "git.commit" => "The full Git commit id.",
                "git.shortCommit" => "The short Git commit id.",
                _ => "The current Git branch.",
            })));
        items.Add(new ReferenceItem("env:NAME", "${env:NAME}", "variable", "text", "An environment variable of the build computer (replace NAME)."));
        return items;
    }

    /// <summary>The type of an asset by its extension: icon, image, text or other.</summary>
    public static string AssetType(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".ico" => "icon",
            ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".svg" => "image",
            ".txt" or ".md" or ".markdown" or ".rtf" => "text",
            _ => "other",
        };

    private static IReadOnlyList<ReferenceItem> Assets(YamlMappingNode? root)
    {
        var items = new List<ReferenceItem>();
        foreach (var (name, value) in Entries(Get(root, "assets")))
        {
            var path = value is YamlMappingNode ? Str(Get(value, "path")) : Str(value);
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            var description = value is YamlMappingNode ? Str(Get(value, "description")) : null;
            items.Add(new ReferenceItem(name, NamedReferences.Asset(name), "asset", AssetType(path), description ?? $"The file {path}.", path));
        }

        return items;
    }

    private static string DefaultCulture(YamlMappingNode? root)
    {
        var language = Str(Get(Get(root, "product"), "language"));
        if (language is not null && UiLanguages.ParseLcid(language) is { } lcid && UiLanguages.Find(lcid) is { } own)
        {
            return own.Culture;
        }

        if (Get(Get(root, "ui"), "languages") is YamlSequenceNode { Children.Count: > 0 } list
            && Str(list.Children[0]) is { } first && UiLanguages.Parse(first) is { } listed)
        {
            return listed.Culture;
        }

        return "en";
    }

    private static IReadOnlyList<ReferenceItem> Texts(YamlMappingNode? root)
    {
        var items = new List<ReferenceItem>();
        var defaultCulture = DefaultCulture(root);
        foreach (var (key, value) in Entries(Get(root, "texts")))
        {
            string? text = Str(value);
            var languages = new List<string>();
            if (value is YamlMappingNode translations)
            {
                foreach (var (cultureText, textNode) in Entries(translations))
                {
                    var culture = UiLanguages.Parse(cultureText)?.Culture ?? cultureText;
                    languages.Add(culture);
                    if (culture == defaultCulture)
                    {
                        text = Str(textNode);
                    }
                }
            }

            items.Add(new ReferenceItem(key, NamedReferences.Text(key), "text", "text",
                languages.Count == 0 ? "A text that is the same in every language." : $"A text in: {string.Join(", ", languages)}.", text));
        }

        return items;
    }

    private static IReadOnlyList<ReferenceItem> BuiltIn()
    {
        static ReferenceItem I(string name, string description, string type = "path") => new(name, $"[{name}]", "builtin", type, description);
        return
        [
            I("INSTALLDIR", "The folder the product is installed in (the end user can change it).", "path"),
            I("ProductName", "The product name.", "text"),
            I("ProductVersion", "The product version.", "text"),
            I("Manufacturer", "The manufacturer.", "text"),
            I("ProgramFiles", "Program Files of the install scope (a per-user install uses the Programs folder of the user). Only at the start of installDir.", "path"),
            I("ProgramFilesFolder", "Program Files (x86): 32-bit programs."),
            I("ProgramFiles64Folder", "Program Files: 64-bit programs."),
            I("CommonFilesFolder", "Common Files (x86): files shared between programs."),
            I("CommonFiles64Folder", "Common Files: 64-bit files shared between programs."),
            I("CommonAppDataFolder", "ProgramData: data shared by all users of the computer."),
            I("LocalAppDataFolder", "AppData\\Local of the user: data of one user, not roaming."),
            I("AppDataFolder", "AppData\\Roaming of the user: data of one user that follows the user."),
            I("WindowsFolder", "The Windows folder."),
            I("SystemFolder", "The 32-bit system folder (System32 on x86, SysWOW64 on x64)."),
            I("System64Folder", "The 64-bit system folder (System32)."),
            I("TempFolder", "The Temp folder of the user."),
            I("DesktopFolder", "The Desktop of the current user."),
            I("ProgramMenuFolder", "The Start menu Programs folder of the current user."),
            I("StartMenuFolder", "The Start menu folder of the current user."),
            I("StartupFolder", "The Startup folder of the current user."),
            I("PersonalFolder", "The Documents folder of the user."),
        ];
    }

    private static IEnumerable<(YamlNode Field, string? PageId)> FieldNodes(YamlMappingNode? root)
    {
        static IEnumerable<YamlNode> InBlocks(YamlNode? blocks)
        {
            foreach (var block in Items(blocks))
            {
                if (Get(block, "field") is { } field)
                {
                    yield return field;
                }

                foreach (var inner in InBlocks(Get(block, "blocks")))
                {
                    yield return inner;
                }

                foreach (var column in Items(Get(block, "columns")))
                {
                    foreach (var inner in InBlocks(column))
                    {
                        yield return inner;
                    }
                }
            }
        }

        foreach (var page in Items(Get(root, "pages")))
        {
            var id = Str(Get(page, "id"));
            foreach (var field in Items(Get(page, "fields")).Concat(InBlocks(Get(page, "blocks"))))
            {
                yield return (field, id);
            }
        }

        foreach (var (screen, definition) in Entries(Get(Get(root, "ui"), "screens")))
        {
            foreach (var field in InBlocks(Get(definition, "blocks")))
            {
                yield return (field, "ui.screens." + screen);
            }
        }
    }

    private static IReadOnlyList<ReferenceItem> Fields(YamlMappingNode? root)
    {
        var items = new List<ReferenceItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (field, page) in FieldNodes(root))
        {
            if (Str(Get(field, "id")) is not { Length: > 0 } id || !seen.Add(id))
            {
                continue;
            }

            var label = Str(Get(field, "label"));
            var type = Str(Get(field, "type")) ?? "text";
            items.Add(new ReferenceItem(id, $"[{id}]", "field", "property",
                $"The answer of the end user{(page is null ? "" : $" on the page '{page}'")}{(label is null ? "" : $": {label}")} ({type} field).", Str(Get(field, "default")))
            {
                Page = page,
                Label = label,
            });
        }

        return items;
    }

    private static IReadOnlyList<ReferenceItem> Searches(YamlMappingNode? root)
    {
        var items = new List<ReferenceItem>();
        var number = 0;
        foreach (var requirement in Items(Get(Get(root, "requirements"), "installed")))
        {
            number++;
            var name = Str(Get(requirement, "name")) ?? $"requirement {number}";
            var property = $"INSTALLO_REQ{number}";
            items.Add(new ReferenceItem(property, $"[{property}]", "search", "property", $"Set by the search for '{name}': the value found (empty when it is not found)."));
        }

        return items;
    }

    private static IReadOnlyList<ReferenceItem> Features(YamlMappingNode? root)
    {
        var items = new List<ReferenceItem>();

        void Add(YamlNode feature)
        {
            if (Str(Get(feature, "id")) is { Length: > 0 } id)
            {
                var title = Str(Get(feature, "title"));
                items.Add(new ReferenceItem(id, id, "feature", "feature", title is null ? "A feature." : $"The feature '{title}'.", title));
            }

            foreach (var inner in Items(Get(feature, "features")))
            {
                Add(inner);
            }
        }

        foreach (var feature in Items(Get(root, "features")))
        {
            Add(feature);
        }

        return items;
    }

    private static IReadOnlyList<ReferenceItem> Services(YamlMappingNode? root)
    {
        var items = new List<ReferenceItem>();
        foreach (var service in Items(Get(root, "services")))
        {
            if (Str(Get(service, "name")) is { Length: > 0 } name)
            {
                var account = Str(Get(service, "account")) ?? ServiceSpec.DefaultAccount;
                items.Add(new ReferenceItem(name, name, "service", "service", $"A service of this project. It runs as {account}.", account));
            }
        }

        return items;
    }

    private static IReadOnlyList<ReferenceItem> Accounts(YamlMappingNode? root)
    {
        static ReferenceItem A(string name, string description) => new(name, name, "account", "account", description);
        var items = new List<ReferenceItem>
        {
            A("Users", "All users of the computer (the Users group)."),
            A("Administrators", "The administrators of the computer."),
            A("Everyone", "Everyone, including guests."),
            A("SYSTEM", "The Local System account that services use."),
            A("Local Service", "The Local Service account: a service with few rights."),
            A("Network Service", "The Network Service account: a service that can use the network."),
            A("Authenticated Users", "Everyone who signed in."),
        };
        foreach (var service in Items(Get(root, "services")))
        {
            if (Str(Get(service, "name")) is { Length: > 0 } name)
            {
                var insert = @"NT SERVICE\" + name;
                items.Add(new ReferenceItem(insert, insert, "account", "account", $"The own account of the service '{name}'."));
            }
        }

        return items;
    }
}
