using Installo.Core.Build.Ui;
using Installo.Core.Model;

namespace Installo.Core.Build;

internal sealed partial class PackagePlanner
{
    // Project texts (${text:key}): classic dialogs and MSI tables use the default language, written at build time.
    // The modern UI keeps the references in pages.json and resolves them at run time (strings resource, Text.<key> lines).

    private IReadOnlyDictionary<string, TextSpec>? _textIndex;

    private string DefaultTextCulture => UiLanguages.Find(_project.Product.Language)?.Culture ?? "en";

    /// <summary>Replaces text references in <paramref name="text"/> by the default language text.</summary>
    private string Tx(string text) =>
        _project.Texts.Count == 0 || !NamedReferences.HasText(text)
            ? text
            : NamedReferences.Resolve(text, _textIndex ??= _project.Texts.ToDictionary(t => t.Name, StringComparer.Ordinal), DefaultTextCulture, DefaultTextCulture);

    private string? TxN(string? text) => text is null ? null : Tx(text);

    private PageSpec TxPage(PageSpec page) =>
        _project.Texts.Count == 0
            ? page
            : page with
            {
                Title = Tx(page.Title),
                Description = TxN(page.Description),
                Fields = [.. page.Fields.Select(TxField)],
                Actions = [.. page.Actions.Select(a => a with { Label = Tx(a.Label) })],
                Blocks = page.Blocks is null ? null : [.. page.Blocks.Select(TxBlock)],
                Buttons = TxButtons(page.Buttons),
            };

    private IReadOnlyList<ButtonSpec>? TxButtons(IReadOnlyList<ButtonSpec>? buttons) =>
        buttons is null || _project.Texts.Count == 0 ? buttons : [.. buttons.Select(b => b with { Text = TxN(b.Text) })];

    private FieldSpec TxField(FieldSpec field) => field with { Label = Tx(field.Label), Hint = TxN(field.Hint) };

    private BlockSpec TxBlock(BlockSpec block) =>
        block with
        {
            Text = TxN(block.Text),
            Field = block.Field is null ? null : TxField(block.Field),
            Action = block.Action is null ? null : block.Action with { Label = Tx(block.Action.Label) },
            Blocks = [.. block.Blocks.Select(TxBlock)],
            Columns = [.. block.Columns.Select(c => (IReadOnlyList<BlockSpec>)[.. c.Select(TxBlock)])],
        };
}
