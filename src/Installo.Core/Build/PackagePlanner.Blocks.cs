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
        }

        json.WriteEndObject();
    }

    /// <summary>The <c>buttons</c> array of a page or screen (docs/ui-blocks.md, "Buttons"): standard buttons by name, custom buttons by id.</summary>
    private static void WriteButtons(Utf8JsonWriter json, IReadOnlyList<ButtonSpec> buttons)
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
                var action = button.Action!;
                json.WriteStartObject("action");
                switch (action.Kind)
                {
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
                    default:
                        json.WriteString("copy", action.Value);
                        break;
                }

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

    private static void WriteScreens(Utf8JsonWriter json, UiSpec ui, IReadOnlyList<string> images, string projectDirectory)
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
                WriteButtons(json, screen.Buttons);
            }

            json.WriteEndObject();
        }

        json.WriteEndObject();
    }
}
