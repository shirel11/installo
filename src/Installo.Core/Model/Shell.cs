namespace Installo.Core.Model;

/// <summary>Where a classic context menu entry appears.</summary>
public enum ContextMenuTarget
{
    /// <summary>Every file (<c>HKCR\*</c>).</summary>
    AllFiles,
    /// <summary>Folders (<c>HKCR\Directory</c>).</summary>
    Folders,
    /// <summary>The empty space inside an open folder (<c>HKCR\Directory\Background</c>).</summary>
    Background,
}

/// <summary>An extra verb of a file association, for example <c>print</c>.</summary>
/// <param name="Name">Verb key (letters and digits), for example <c>print</c>.</param>
/// <param name="Label">Menu text, for example <c>&amp;Print</c>. Defaults to the verb name.</param>
/// <param name="Arguments">Command line arguments; <c>%1</c> is the file. Default <c>"%1"</c>.</param>
public sealed record ShellVerbSpec(string Name, string? Label = null, string? Arguments = null);

/// <summary>
/// A file association (YAML <c>fileAssociations:</c>): one ProgId opened by an installed program for one or more extensions.
/// </summary>
/// <param name="Extensions">Extensions with the leading dot, for example <c>.acme</c>.</param>
/// <param name="ProgId">ProgId; derived from the product name and the first extension when null.</param>
/// <param name="Description">Description shown in Explorer, for example "Acme document".</param>
/// <param name="Program">Installed program (relative to the install folder) that opens the files.</param>
/// <param name="Arguments">Arguments of the open command; <c>%1</c> is the file. Default <c>"%1"</c>.</param>
/// <param name="Icon">Installed file that holds the icon (null: the program itself).</param>
/// <param name="IconIndex">Icon index inside <paramref name="Icon"/>.</param>
/// <param name="Verbs">Additional verbs besides <c>open</c>.</param>
/// <param name="ContentType">MIME type written as <c>Content Type</c> of each extension.</param>
/// <param name="SetAsDefault">Also write the extension's default value, which claims an extension nobody owns yet. Never touches UserChoice.</param>
/// <param name="Feature">Owning feature id (null: the feature of the program).</param>
public sealed record FileAssociationSpec(
    IReadOnlyList<string> Extensions,
    string? ProgId,
    string Description,
    string Program,
    string? Arguments = null,
    string? Icon = null,
    int IconIndex = 0,
    IReadOnlyList<ShellVerbSpec>? Verbs = null,
    string? ContentType = null,
    bool SetAsDefault = false,
    string? Feature = null);

/// <summary>A URL protocol handler (YAML <c>protocols:</c>), for example <c>acme://</c>.</summary>
/// <param name="Scheme">Scheme without the colon, for example <c>acme</c>.</param>
/// <param name="Description">Description; default <c>URL:&lt;scheme&gt; Protocol</c>.</param>
/// <param name="Program">Installed program that handles the URL.</param>
/// <param name="Arguments">Command line arguments; <c>%1</c> is the URL. Default <c>"%1"</c>.</param>
/// <param name="Icon">Installed file that holds the icon (null: the program itself).</param>
/// <param name="IconIndex">Icon index inside <paramref name="Icon"/>.</param>
/// <param name="Feature">Owning feature id (null: the feature of the program).</param>
public sealed record ProtocolSpec(
    string Scheme,
    string? Description,
    string Program,
    string? Arguments = null,
    string? Icon = null,
    int IconIndex = 0,
    string? Feature = null);

/// <summary>A classic Explorer context menu entry (YAML <c>contextMenu:</c>).</summary>
/// <param name="Name">Menu text.</param>
/// <param name="Id">Verb key; derived from the name when null.</param>
/// <param name="Program">Installed program that runs.</param>
/// <param name="Arguments">Command line arguments; <c>%1</c> is the item, <c>%V</c> the folder for the background. Default depends on the place.</param>
/// <param name="Icon">Installed file that holds the menu icon (null: no icon).</param>
/// <param name="IconIndex">Icon index inside <paramref name="Icon"/>.</param>
/// <param name="On">Places other than file types: all files, folders, folder background.</param>
/// <param name="Extensions">File types (with the leading dot) that get the entry.</param>
/// <param name="Feature">Owning feature id (null: the feature of the program).</param>
public sealed record ContextMenuSpec(
    string Name,
    string? Id,
    string Program,
    string? Arguments = null,
    string? Icon = null,
    int IconIndex = 0,
    IReadOnlyList<ContextMenuTarget>? On = null,
    IReadOnlyList<string>? Extensions = null,
    string? Feature = null);
