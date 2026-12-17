namespace Installo.Core.Model;

/// <summary>What a custom footer button does when the end user clicks it (YAML <c>action:</c> of an item of <c>buttons:</c>).</summary>
public enum ButtonActionKind
{
    /// <summary>Opens an https address in the default browser.</summary>
    Open,
    /// <summary>Starts a program the end user clicked, in the installer UI's user context (never elevated).</summary>
    Run,
    /// <summary>Goes to a custom page (by id) or to a standard screen (by name).</summary>
    Goto,
    /// <summary>Copies a text to the clipboard (may contain <c>[PROPERTY]</c> references).</summary>
    Copy,
    /// <summary>Sets a public property on the UI side (screen action rules only).</summary>
    Set,
    /// <summary>Shows a message box with one OK button (screen action rules only).</summary>
    Message,
}

/// <summary>The action of a custom footer button.</summary>
/// <param name="Kind">Which action.</param>
/// <param name="Value">Address or installed file path (open), command (run), page id or screen name (goto), text (copy), property name (set), text (message).</param>
public sealed record ButtonActionSpec(ButtonActionKind Kind, string Value)
{
    /// <summary>Arguments of a <see cref="ButtonActionKind.Run"/> action, with <c>[PROPERTY]</c> references.</summary>
    public string? Args { get; init; }

    /// <summary>Wait for a <see cref="ButtonActionKind.Run"/> command to end (the footer is disabled with a spinner meanwhile).</summary>
    public bool Wait { get; init; }

    /// <summary>The value a <see cref="ButtonActionKind.Set"/> action gives the property (empty clears it). May contain <c>[PROPERTY]</c> references.</summary>
    public string? NewValue { get; init; }

    /// <summary>
    /// An <see cref="ButtonActionKind.Open"/> action whose value was written as one <c>${asset:Name}</c> reference: <see cref="Value"/> is the path of
    /// the asset (relative to the YAML file, or absolute) and the installer carries the file itself, so the installer UI can open it on any screen.
    /// </summary>
    public bool Bundled { get; init; }

    /// <summary>Title of a <see cref="ButtonActionKind.Message"/> box, or null for the product name.</summary>
    public string? Title { get; init; }

    /// <summary>Icon of a <see cref="ButtonActionKind.Message"/> box: <c>info</c>, <c>warning</c> or <c>error</c>.</summary>
    public string MessageKind { get; init; } = "info";
}

/// <summary>
/// One button of the footer of a custom page or a standard screen (YAML <c>buttons:</c>). Either a standard button
/// (<see cref="Standard"/> is back, next or cancel) with an optional new text or hidden, or a custom button
/// (<see cref="Standard"/> is null) with <see cref="Id"/>, <see cref="Text"/> and <see cref="Action"/>. See <c>docs/ui-blocks.md</c>.
/// </summary>
public sealed record ButtonSpec
{
    /// <summary><c>back</c>, <c>next</c> or <c>cancel</c> for a standard button, null for a custom one.</summary>
    public string? Standard { get; init; }

    /// <summary>Id of a custom button (a page-like identifier, unique on the screen).</summary>
    public string? Id { get; init; }

    /// <summary>Replaces the label (standard) or is the label (custom). May be a <c>${text:key}</c> reference.</summary>
    public string? Text { get; init; }

    /// <summary>A standard button that is not shown (not <c>next</c>).</summary>
    public bool Hidden { get; init; }

    /// <summary>The action of a custom button.</summary>
    public ButtonActionSpec? Action { get; init; }

    /// <summary>Custom button side: <c>end</c> (with the standard buttons, the default) or <c>start</c> (from the inline start edge).</summary>
    public string Side { get; init; } = "end";

    /// <summary>Custom button look: <c>default</c>, <c>primary</c> or <c>link</c>.</summary>
    public string Style { get; init; } = "default";

    /// <summary>MSI condition under which a custom button is shown.</summary>
    public string? When { get; init; }

    /// <summary>True for a custom button.</summary>
    public bool IsCustom => Standard is null;
}

/// <summary>Rules about footer buttons shared by the parser, the builder and the preview.</summary>
public static class ButtonRules
{
    /// <summary>The standard footer buttons.</summary>
    public static readonly IReadOnlyList<string> StandardNames = ["back", "next", "cancel"];

    /// <summary>Standard screens a <c>goto</c> button can jump to (the questions before the install).</summary>
    public static readonly IReadOnlyList<string> GotoScreens = ["welcome", "license", "folder", "features", "ready"];

    /// <summary>
    /// The visual order of the standard buttons when a <c>buttons</c> list names <paramref name="listed"/> (in the order of the list).
    /// A standard button that is not in the list keeps its default place relative to the others: it goes before the first listed
    /// standard button that follows it in the default order (back, next, cancel), or after the last listed one when none does.
    /// The installer UI (native) and the classic dialogs both follow this rule; custom buttons are never moved by it.
    /// </summary>
    public static IReadOnlyList<string> StandardOrder(IEnumerable<string> listed)
    {
        var names = StandardNames.ToList();
        var order = listed.Where(names.Contains).Distinct(StringComparer.Ordinal).ToList();
        foreach (var name in names)
        {
            if (order.Contains(name))
            {
                continue;
            }

            var rank = names.IndexOf(name);
            var at = order.FindIndex(o => names.IndexOf(o) > rank);
            order.Insert(at < 0 ? order.Count : at, name);
        }

        return order;
    }

    /// <summary>Longest label of a footer button.</summary>
    public const int MaxTextLength = 60;
}
