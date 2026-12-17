using System.Text.Json;
using Installo.Core.Build.Ui;
using Installo.Core.Model;

namespace Installo.Core.Build;

// pages.json version 2: blocks on custom pages and the edited standard screens (docs/ui-blocks.md).
internal sealed partial class PackagePlanner
{
    private static void WriteBlocks(Utf8JsonWriter json, string? name, IEnumerable<BlockSpec> blocks, IReadOnlyList<string> images, string projectDirectory)
    {
        if (name is null)
        {
            json.WriteStartArray();
        }
        else
        {
            json.WriteStartArray(name);
        }

        foreach (var block in blocks)
        {
            WriteBlock(json, block, images, projectDirectory);
        }

        json.WriteEndArray();
    }

    private static void WriteBlock(Utf8JsonWriter json, BlockSpec block, IReadOnlyList<string> images, string projectDirectory)
    {
        json.WriteStartObject();
        json.WriteString("kind", char.ToLowerInvariant(block.Kind.ToString()[0]) + block.Kind.ToString()[1..]);
        WriteIfSet(json, "id", block.Id);
        switch (block.Kind)
        {
            case BlockKind.Text:
                json.WriteString("text", block.Text);
                json.WriteString("style", block.Style ?? "body");
                WriteIfSet(json, "when", block.When);
                break;
            case BlockKind.Field:
                json.WritePropertyName("field");
                WriteField(json, block.Field!);
                break;
            case BlockKind.Image:
                var index = images.ToList().FindIndex(p => string.Equals(p, UiBlocks.ResolvePath(projectDirectory, block.Image!), StringComparison.OrdinalIgnoreCase));
                json.WriteString("image", UiBlocks.ImageName(Math.Max(index, 0)));
                if (block.Height is { } height)
                {
                    json.WriteNumber("height", height);
                }

                json.WriteString("align", block.Align ?? "start");
                WriteIfSet(json, "when", block.When);
                break;
            case BlockKind.Link:
                json.WriteString("text", block.Text);
                json.WriteString("url", block.Url);
                WriteIfSet(json, "when", block.When);
                break;
            case BlockKind.Action:
                json.WriteStartObject("action");
                WriteActionBody(json, block.Action!);
                json.WriteEndObject();
                break;
            case BlockKind.Group:
                json.WriteString("text", block.Text ?? string.Empty);
                WriteIfSet(json, "when", block.When);
                WriteBlocks(json, "blocks", block.Blocks, images, projectDirectory);
                break;
            case BlockKind.Columns:
                WriteIfSet(json, "when", block.When);
                json.WriteStartArray("columns");
                foreach (var column in block.Columns)
                {
                    WriteBlocks(json, null, column, images, projectDirectory);
                }

                json.WriteEndArray();
                break;
            case BlockKind.Spacer:
                json.WriteString("size", block.Size ?? "medium");
                break;
            case BlockKind.Part:
                json.WriteString("part", block.Part);
                WriteIfSet(json, "when", block.When);
                break;
            case BlockKind.Button:
                json.WriteString("text", block.Text);
                if (block.Style is { } buttonStyle && buttonStyle != "default")
                {
                    json.WriteString("style", buttonStyle);
                }

                WriteIfSet(json, "when", block.When);
                break;
            case BlockKind.Divider:
                WriteIfSet(json, "when", block.When);
                break;
            case BlockKind.Callout:
                json.WriteString("text", block.Text);
                WriteIfSet(json, "title", block.Title);
                if (block.CalloutKind is { } tone && tone != "info")
                {
                    json.WriteString("tone", tone);
                }

                WriteIfSet(json, "when", block.When);
                break;
            case BlockKind.List:
                json.WriteStartArray("items");
                foreach (var item in block.Items)
                {
                    json.WriteStringValue(item);
                }

                json.WriteEndArray();
                if (block.Marker is { } marker && marker != "bullet")
                {
                    json.WriteString("marker", marker);
                }

                WriteIfSet(json, "when", block.When);
                break;
        }

        if (block.Appearance is { } appearance)
        {
            WriteAppearance(json, appearance);
        }

        json.WriteEndObject();
    }

    /// <summary>The <c>appearance</c> object of a block: only the keys that were written, in the order of docs/ui-blocks.md.</summary>
    private static void WriteAppearance(Utf8JsonWriter json, BlockAppearance a)
    {
        json.WriteStartObject("appearance");
        if (a.Size is { } size)
        {
            json.WriteNumber("size", size);
        }

        WriteIfSet(json, "weight", a.Weight);
        if (a.Italic is { } italic)
        {
            json.WriteBoolean("italic", italic);
        }

        if (a.Underline is { } underline)
        {
            json.WriteBoolean("underline", underline);
        }

        WriteIfSet(json, "color", a.Color);
        WriteIfSet(json, "background", a.Background);
        WriteIfSet(json, "border", a.Border);
        foreach (var (name, value) in new (string, int?)[] { ("borderWidth", a.BorderWidth), ("radius", a.Radius), ("padding", a.Padding) })
        {
            if (value is { } number)
            {
                json.WriteNumber(name, number);
            }
        }

        WriteIfSet(json, "align", a.Align);
        foreach (var (name, value) in new (string, int?)[] { ("width", a.Width), ("spaceBefore", a.SpaceBefore), ("spaceAfter", a.SpaceAfter) })
        {
            if (value is { } number)
            {
                json.WriteNumber(name, number);
            }
        }

        json.WriteEndObject();
    }

    /// <summary>The <c>buttons</c> array of a page or screen (docs/ui-blocks.md, "Buttons"): standard buttons by name, custom buttons by id.</summary>
    private static void WriteButtons(Utf8JsonWriter json, IReadOnlyList<ButtonSpec> buttons, IReadOnlyList<string> docs, string projectDirectory)
    {
        json.WriteStartArray("buttons");
        foreach (var button in buttons)
        {
            json.WriteStartObject();
            if (button.Standard is not null)
            {
                json.WriteString("button", button.Standard);
                WriteIfSet(json, "text", button.Text);
                if (button.Hidden)
                {
                    json.WriteBoolean("hidden", true);
                }
            }
            else
            {
                json.WriteString("id", button.Id);
                json.WriteString("text", button.Text);
                json.WriteStartObject("action");
                WriteActionKeys(json, button.Action!, docs, projectDirectory);
                json.WriteEndObject();
                if (button.Side != "end")
                {
                    json.WriteString("side", button.Side);
                }

                if (button.Style != "default")
                {
                    json.WriteString("style", button.Style);
                }

                WriteIfSet(json, "when", button.When);
            }

            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    /// <summary>The keys of one action, written into the object that holds it: <c>open</c>, <c>run</c> (+ <c>args</c>, <c>wait</c>), <c>goto</c>, <c>copy</c>, <c>set</c> (+ <c>value</c>) or <c>message</c> (+ <c>title</c>, <c>kind</c>).</summary>
    private static void WriteActionKeys(Utf8JsonWriter json, ButtonActionSpec action, IReadOnlyList<string> docs, string projectDirectory)
    {
        switch (action.Kind)
        {
            case ButtonActionKind.Open when action.Bundled:
                // a file carried in the installer: "open" is its file name, "bundle" the resource that holds it (doc0.html, ...)
                var full = UiBlocks.ResolvePath(projectDirectory, action.Value);
                json.WriteString("open", Path.GetFileName(full));
                json.WriteString("bundle", UiBlocks.BundledName(Math.Max(docs.ToList().FindIndex(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase)), 0), full));
                break;
            case ButtonActionKind.Open:
                json.WriteString("open", action.Value);
                break;
            case ButtonActionKind.Run:
                json.WriteString("run", action.Value);
                WriteIfSet(json, "args", action.Args);
                if (action.Wait)
                {
                    json.WriteBoolean("wait", true);
                }

                break;
            case ButtonActionKind.Goto:
                json.WriteString("goto", action.Value);
                break;
            case ButtonActionKind.Set:
                json.WriteString("set", action.Value);
                WriteIfSet(json, "value", action.NewValue);
                break;
            case ButtonActionKind.Message:
                json.WriteString("message", action.Value);
                WriteIfSet(json, "title", action.Title);
                if (action.MessageKind != "info")
                {
                    json.WriteString("kind", action.MessageKind);
                }

                break;
            default:
                json.WriteString("copy", action.Value);
                break;
        }
    }

    /// <summary>The <c>rules</c> array of a page or screen (docs/ui-blocks.md, "Actions"): <c>on</c>, <c>target</c>, <c>when</c> and the keys of the action.</summary>
    private static void WriteRules(Utf8JsonWriter json, IReadOnlyList<ScreenActionSpec> rules, IReadOnlyList<string> docs, string projectDirectory)
    {
        json.WriteStartArray("rules");
        foreach (var rule in rules)
        {
            json.WriteStartObject();
            json.WriteString("on", rule.Trigger.ToString().ToLowerInvariant());
            WriteIfSet(json, "target", rule.Target);
            WriteIfSet(json, "when", rule.When);
            WriteActionKeys(json, rule.Action, docs, projectDirectory);
            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    private static void WriteActionBody(Utf8JsonWriter json, PageActionSpec action)
    {
        json.WriteString("label", action.Label);
        json.WriteString("run", action.Run);
        WriteIfSet(json, "arguments", action.Arguments);
    }

    /// <summary>The <c>features</c> array of pages.json: id, parent, title, description, default, required, hidden, size (bytes), parents first.</summary>
    private static void WriteFeatures(Utf8JsonWriter json, IReadOnlyList<FeatureSpec> features, IReadOnlyDictionary<string, long>? sizes)
    {
        json.WriteStartArray("features");
        foreach (var feature in features)
        {
            json.WriteStartObject();
            json.WriteString("id", feature.Id);
            WriteIfSet(json, "parent", feature.Parent);
            json.WriteString("title", feature.Title);
            WriteIfSet(json, "description", feature.Description);
            json.WriteBoolean("default", feature.Default);
            if (feature.Required)
            {
                json.WriteBoolean("required", true);
            }

            if (feature.Hidden)
            {
                json.WriteBoolean("hidden", true);
            }

            if (sizes is not null && sizes.TryGetValue(feature.Id, out var size) && size > 0)
            {
                json.WriteNumber("size", size);
            }

            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    private static void WriteScreens(Utf8JsonWriter json, UiSpec ui, IReadOnlyList<string> images, IReadOnlyList<string> docs, string projectDirectory)
    {
        json.WriteStartObject("screens");
        foreach (var screen in ui.Screens!)
        {
            json.WriteStartObject(screen.Name);
            WriteIfSet(json, "title", screen.Title);
            if (screen.Description is not null)
            {
                json.WriteString("description", screen.Description);
            }

            if (screen.Hidden)
            {
                json.WriteBoolean("hidden", true);
            }

            if (screen.Flow != ScreenFlow.Both)
            {
                json.WriteString("flow", screen.Flow.ToString().ToLowerInvariant());
            }

            if (screen.Blocks is not null)
            {
                WriteBlocks(json, "blocks", screen.Blocks, images, projectDirectory);
            }

            if (screen.Card is { } card)
            {
                json.WriteBoolean("card", card);
            }

            if (screen.Buttons is { Count: > 0 })
            {
                WriteButtons(json, screen.Buttons, docs, projectDirectory);
            }

            if (screen.Rules is { Count: > 0 })
            {
                WriteRules(json, screen.Rules, docs, projectDirectory);
            }

            json.WriteEndObject();
        }

        json.WriteEndObject();
    }
}
