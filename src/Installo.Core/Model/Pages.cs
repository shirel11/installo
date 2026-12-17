namespace Installo.Core.Model;

/// <summary>A custom wizard page built from fields (YAML <c>pages:</c>).</summary>
/// <param name="Id">Page id (identifier).</param>
/// <param name="Title">Page title.</param>
/// <param name="Description">Optional subtitle.</param>
/// <param name="When">Optional MSI condition, for example <c>&amp;Server=3</c> or a field condition like <c>DB_AUTH = "SQL"</c>.</param>
/// <param name="Fields">Inputs on the page, in order. For a page with <paramref name="Blocks"/> these are the fields found anywhere in the blocks.</param>
/// <param name="Actions">Buttons that run a built-in check. For a page with <paramref name="Blocks"/> these are the action blocks.</param>
/// <param name="Blocks">Free layout of the page (YAML <c>blocks:</c>), or null for the plain list of fields and actions.</param>
/// <param name="Buttons">The footer buttons (YAML <c>buttons:</c>), or null for the default set and order.</param>
public sealed record PageSpec(
    string Id,
    string Title,
    string? Description,
    string? When,
    IReadOnlyList<FieldSpec> Fields,
    IReadOnlyList<PageActionSpec> Actions,
    IReadOnlyList<BlockSpec>? Blocks = null,
    IReadOnlyList<ButtonSpec>? Buttons = null)
{
    /// <summary>YAML <c>card</c>: the page content sits on the bordered card; null means true.</summary>
    public bool? Card { get; init; }

    /// <summary>YAML <c>flow</c>: shown in a new install only, in an upgrade only, or in both (the default).</summary>
    public ScreenFlow Flow { get; init; }

    /// <summary>YAML <c>actions</c> of a page with blocks: the rules that run on a trigger (see <c>docs/ui-blocks.md</c>, "Actions"), or null.</summary>
    public IReadOnlyList<ScreenActionSpec>? Rules { get; init; }
}

/// <summary>Input type of a <see cref="FieldSpec"/>.</summary>
public enum FieldType
{
    /// <summary>Single line text.</summary>
    Text,
    /// <summary>Masked text; the property is hidden from logs.</summary>
    Password,
    /// <summary>Integer with optional Min/Max.</summary>
    Number,
    /// <summary>TCP port 1 to 65535.</summary>
    Port,
    /// <summary>Folder path with a Browse button.</summary>
    Path,
    /// <summary>One of Options (radio buttons or a combo box).</summary>
    Choice,
    /// <summary>Boolean; the property is "1" when checked and empty otherwise.</summary>
    Checkbox,
    /// <summary>URL.</summary>
    Url,
    /// <summary>E-mail address.</summary>
    Email,
    /// <summary>Multi line text; the value keeps its line breaks.</summary>
    Multiline,
}

/// <summary>One input on a custom page. Its value is stored in the public property <see cref="Id"/>.</summary>
/// <param name="Id">Public property name (upper case), passable on the command line for silent installs.</param>
/// <param name="Label">Label shown next to the input.</param>
/// <param name="Type">Input type.</param>
/// <param name="Default">Default value.</param>
/// <param name="Required">The page cannot continue while empty.</param>
/// <param name="When">Show only when this condition holds, for example <c>DB_AUTH = "SQL"</c>.</param>
/// <param name="Options">Values for <see cref="FieldType.Choice"/>.</param>
/// <param name="Pattern">Regular expression the value must match.</param>
/// <param name="Min">Minimum for Number.</param>
/// <param name="Max">Maximum for Number.</param>
/// <param name="Hint">Help text under the input.</param>
public sealed record FieldSpec(
    string Id,
    string Label,
    FieldType Type,
    string? Default = null,
    bool Required = false,
    string? When = null,
    IReadOnlyList<string>? Options = null,
    string? Pattern = null,
    int? Min = null,
    int? Max = null,
    string? Hint = null)
{
    /// <summary>Number of visible lines of a <see cref="FieldType.Multiline"/> field (2 to 8), or null for the default (3).</summary>
    public int? Rows { get; init; }

    /// <summary>YAML <c>checks</c>: validations of the value of this field, run when the user presses Next and again when the install starts (see <c>docs/steps.md</c>).</summary>
    public IReadOnlyList<CheckSpec> Checks { get; init; } = [];
}

/// <summary>A button on a custom page that runs a built-in check against the entered values.</summary>
/// <param name="Label">Button text.</param>
/// <param name="Run">test-sql, test-port, test-http or test-path.</param>
/// <param name="Arguments">Check arguments with property references, for example <c>Server=[DB_SERVER];Database=[DB_NAME]</c>.</param>
public sealed record PageActionSpec(string Label, string Run, string? Arguments = null);
