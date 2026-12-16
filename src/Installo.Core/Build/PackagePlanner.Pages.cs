using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Installo.Core.Build.Ui;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Build;

/// <summary>Custom wizard pages: properties, classic dialogs (through <see cref="UiOptions.Pages"/>) and the <c>pages.json</c> resource of the modern UI.</summary>
/// <remarks>
/// Every field becomes a public property: a Property row with its default (not for passwords), an entry in SecureCustomProperties
/// (so it can be passed on the msiexec command line, which is also how a silent install sets it) and, for passwords, an entry in
/// MsiHiddenProperties (kept out of the log). The modern UI reads <c>pages.json</c> from the MsiEmbeddedUI table; its schema is
/// documented in <c>src/Native/EmbeddedUi/PagesModel.h</c>.
/// </remarks>
internal sealed partial class PackagePlanner
{
    /// <summary>Resource name of the page definition inside the MsiEmbeddedUI table.</summary>
    public const string PagesResourceName = "pages.json";

    private static readonly IReadOnlySet<string> ReservedPropertyNames = Parsing.PropertyNameRules.Reserved;

    private string? _pagesJsonPath;

    /// <summary>Pages that passed validation, in YAML order.</summary>
    private IReadOnlyList<PageSpec> _pages = [];

    /// <summary>The pages as classic dialogs: a tall page with blocks is split into several parts.</summary>
    private IReadOnlyList<PageSpec> _classicPages = [];

    [GeneratedRegex(@"\[(?<name>[A-Z_][A-Z0-9_]*)\]")]
    private static partial Regex ArgumentReference();

    private void BuildPages()
    {
        _pages = [];
        _classicPages = [];
        var ui = _project.Ui ?? UiSpec.Default;
        if (_project.Pages.Count == 0 && ui.Screens is not { Count: > 0 } && !FeatureScreen.Needed(_features, ui) && !ui.LaunchCustomized)
        {
            return;
        }

        var style = ui.Style;
        var screenFields = UiBlocks.ScreenFields(ui);
        var ok = ValidatePages(screenFields);
        if (!ok)
        {
            return;
        }

        _pages = _project.Pages;
        _classicPages = [.. _pages.Select(TxPage).SelectMany(p => PageLayout.ClassicPages(p) ?? [p])];
        foreach (var field in _pages.SelectMany(p => p.Fields).Concat(screenFields))
        {
            _secureProperties.Add(field.Id);
            if (field.Type == FieldType.Password)
            {
                _hiddenProperties.Add(field.Id);
            }
            else if (!string.IsNullOrEmpty(field.Default))
            {
                _generatedProperties[field.Id] = field.Default;
            }
            else if (PageLayout.UsesRadios(field))
            {
                // A radio button group needs a Property row (ICE34); with no default the first option is selected.
                _generatedProperties[field.Id] = field.Options![0];
            }
        }

        if (style == UiStyle.None)
        {
            if (_pages.Count > 0 || screenFields.Count > 0)
            {
                Report(Severity.Warning, PageBuildCodes.PagesNotShown,
                    "ui.style is none, so the custom pages are not shown. The fields still exist as properties with their defaults and can be set on the msiexec command line.");
            }

            _pages = [];
            _classicPages = [];
            return;
        }

        if (style == UiStyle.Classic && (_pages.Any(p => p.Actions.Count > 0) || UiBlocks.All([], ui).Any(b => b.Kind == BlockKind.Action)))
        {
            Report(Severity.Warning, PageBuildCodes.PagesNotShown,
                "Page actions (test buttons) run only in the modern UI. ui.style is classic, so the buttons are not shown.");
        }

        if (ui.Screens?.Any(s => s.Blocks is not null) == true)
        {
            Report(Severity.Info, PageBuildCodes.StandardScreenBlocks,
                "The layout (blocks) of the standard screens is used only by the modern UI. The classic dialogs, which are the fallback, apply only hidden (for the folder screen).",
                ui.Screens.First(s => s.Blocks is not null));
        }

        ReportClassicButtons(ui);
        if (ui.Screens?.Any(s => s.Name == FeatureScreen.Name && !s.Hidden) == true && !FeatureSpec.HasUserChoice(_features))
        {
            Report(Severity.Info, FeatureBuildCodes.FeaturesScreenNotShown,
                "ui.screens.features is set, but no feature is both optional and visible, so the features screen is not shown. Add a feature that is not required and not hidden.");
        }

        if (style == UiStyle.Modern)
        {
            WritePagesResource();
        }
    }

    // The classic dialogs show only goto buttons that lead to a classic dialog (at most two). One info per screen or page that loses any.
    private void ReportClassicButtons(UiSpec ui)
    {
        var license = _project.Product.License is { Length: > 0 };
        var installDir = ui.Screens?.Any(s => s.Name == "folder" && s.Hidden) != true;
        var features = _project.Features.Count > 1 && _project.Features.Any(f => !f.Hidden) && ui.Screens?.Any(s => s.Name == "features" && s.Hidden) != true;
        var lists = _project.Pages.Where(p => p.Buttons is not null).Select(p => (Name: $"page '{p.Id}'", Buttons: p.Buttons!, At: (object)p))
            .Concat((ui.Screens ?? []).Where(s => s.Buttons is not null).Select(s => (Name: $"screen '{s.Name}'", Buttons: s.Buttons!, At: (object)s)));
        // one message for the whole build (not one per screen), located at the first entry
        var affected = new List<string>();
        object? first = null;
        foreach (var (name, buttons, at) in lists)
        {
            var (_, omitted) = Ui.DialogCatalog.SplitCustom(buttons, t => Ui.DialogCatalog.TargetDialog(t, _project.Pages, license, installDir, features));
            if (omitted.Count > 0)
            {
                affected.Add($"the {name} ({string.Join(", ", omitted.Select(b => b.Id))})");
                first ??= at;
            }
        }

        if (affected.Count > 0)
        {
            Report(Severity.Info, PageBuildCodes.ClassicButtonsOmitted,
                $"The custom buttons of {string.Join(", ", affected)} are shown only by the modern UI: the classic dialogs (the fallback) show only a goto to a classic dialog, at most {Ui.DialogCatalog.MaxCustomButtons} per dialog.", first);
        }
    }

    private bool ValidatePages(IReadOnlyList<FieldSpec> screenFields)
    {
        var errors = false;
        var userProperties = new HashSet<string>(_project.Properties.Keys, StringComparer.Ordinal);
        foreach (var field in screenFields)
        {
            if (FieldProblem(field, userProperties) is { } problem)
            {
                Report(Severity.Error, PageBuildCodes.InvalidPage, $"Field id '{field.Id}' in a standard screen {problem}.");
                errors = true;
            }
        }

        foreach (var page in _project.Pages)
        {
            _at = page;
            if (DialogCatalog.PageDialogPrefix.Length + page.Id.Length > 64)
            {
                Report(Severity.Error, PageBuildCodes.InvalidPage, $"Page id '{page.Id}' is too long (at most {64 - DialogCatalog.PageDialogPrefix.Length} characters).");
                errors = true;
            }

            foreach (var field in page.Fields)
            {
                if (FieldProblem(field, userProperties) is { } problem)
                {
                    Report(Severity.Error, PageBuildCodes.InvalidPage, $"Field id '{field.Id}' in page '{page.Id}' {problem}.");
                    errors = true;
                }
            }

            var parts = PageLayout.ClassicPages(page);
            if (parts is { Count: > 1 })
            {
                if (DialogCatalog.PageDialogPrefix.Length + parts[^1].Id.Length > 64)
                {
                    Report(Severity.Error, PageBuildCodes.InvalidPage, $"Page id '{page.Id}' is too long: the page is split into {parts.Count} classic dialogs, so at most {64 - DialogCatalog.PageDialogPrefix.Length - 2} characters are allowed.");
                    errors = true;
                }

                Report(Severity.Info, PageBuildCodes.PageSplit,
                    $"Page '{page.Id}' is too tall for one classic dialog, so the classic UI (the fallback) shows it split into {parts.Count} dialogs. The modern UI scrolls and is not affected.");
            }
            else if (parts is null)
            {
                Report(Severity.Error, PageBuildCodes.PageTooTall,
                    $"Page '{page.Id}' has too many fields for the classic dialog ({PageLayout.Height(page) - PageLayout.RowGap} of {PageLayout.Bottom - PageLayout.Top} units). Split it into two pages (a choice with up to {PageLayout.MaxRadioOptions} options takes one line per option; a longer list is a drop-down).");
                errors = true;
            }

            CheckActionArguments($"page '{page.Id}'", page.Actions, screenFields);
        }

        _at = null;
        foreach (var screen in _project.Ui?.Screens ?? [])
        {
            var actions = BlockWalker.Flatten(screen.Blocks ?? []).Where(b => b.Kind == BlockKind.Action).Select(b => b.Action!);
            CheckActionArguments($"screen '{screen.Name}'", [.. actions], screenFields);
        }

        if (PageLayout.LongestRouteCondition([.. _project.Pages.SelectMany(p => PageLayout.ClassicPages(p) ?? [p])]) > PageLayout.MaxConditionLength)
        {
            Report(Severity.Error, PageBuildCodes.ConditionTooLong,
                $"The 'when' conditions of the pages are too long to chain: the wizard navigation condition would exceed {PageLayout.MaxConditionLength} characters. Shorten the conditions or use fewer conditional pages.");
            errors = true;
        }

        return !errors;
    }

    private static string? FieldProblem(FieldSpec field, ISet<string> userProperties)
    {
        if (field.Id.Length > 40)
        {
            return "is too long (at most 40 characters)";
        }

        if (ReservedPropertyNames.Contains(field.Id) || field.Id.StartsWith("INSTALLO_", StringComparison.Ordinal))
        {
            return "is reserved by Windows Installer or Installo";
        }

        return userProperties.Contains(field.Id)
            ? "is also defined in 'properties'. A page field is the property: remove it from 'properties' and use the field's 'default'"
            : null;
    }

    private void CheckActionArguments(string owner, IReadOnlyList<PageActionSpec> actions, IReadOnlyList<FieldSpec> screenFields)
    {
        var known = _project.Pages.SelectMany(p => p.Fields).Concat(screenFields).Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var action in actions.Where(a => a.Arguments is not null))
        {
            foreach (Match reference in ArgumentReference().Matches(action.Arguments!))
            {
                var name = reference.Groups["name"].Value;
                if (!known.Contains(name) && !_project.Properties.ContainsKey(name))
                {
                    Report(Severity.Warning, PageBuildCodes.UnknownPropertyInAction,
                        $"The arguments of action '{action.Label}' on {owner} refer to [{name}], which is not a field. It is replaced with the property value at run time (empty when unset).");
                }
            }
        }
    }

    private void WritePagesResource()
    {
        try
        {
            Directory.CreateDirectory(_scratchDirectory);
            var path = Path.Combine(_scratchDirectory, "installo-pages-" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllBytes(path, PagesJson(_pages, _project.Ui, _project.ProjectDirectory, _features, _featureSizes));
            TemporaryFiles.Add(path);
            _pagesJsonPath = path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Report(Severity.Error, PageBuildCodes.PagesResourceFailed, $"The page definition for the modern UI could not be written: {ex.Message}");
        }
    }

    /// <summary>
    /// The page definition read by the modern UI: UTF-8 without a byte order mark, camel case, and no null or empty entries.
    /// Password fields carry no default. <c>version</c> is 1.
    /// </summary>
    internal static byte[] PagesJson(IReadOnlyList<PageSpec> pages) => PagesJson(pages, null, "");

    /// <summary>
    /// Same as <see cref="PagesJson(IReadOnlyList{PageSpec})"/>, but <c>version</c> is 2 when a page has blocks or <paramref name="ui"/> edits
    /// standard screens (see <c>docs/ui-blocks.md</c>), and 3 when any page or screen has <c>buttons</c>. Otherwise the output is version 1,
    /// byte for byte as before.
    /// </summary>
    /// <param name="pages">The pages.</param>
    /// <param name="ui">The UI settings with the screen edits, or null.</param>
    /// <param name="projectDirectory">Folder of the YAML file; image paths are resolved against it to name them img0, img1, ...</param>
    /// <param name="features">The features of the project: when the <c>features</c> screen is needed they are written as <c>features</c> (see <c>docs/ui-blocks.md</c>), otherwise ignored.</param>
    /// <param name="featureSizes">Installed bytes of the files of each feature, or null.</param>
    internal static byte[] PagesJson(IReadOnlyList<PageSpec> pages, UiSpec? ui, string projectDirectory,
        IReadOnlyList<FeatureSpec>? features = null, IReadOnlyDictionary<string, long>? featureSizes = null)
    {
        var version2 = UiBlocks.Used(pages, ui, features);
        var version = UiBlocks.ButtonsUsed(pages, ui) ? 3 : version2 ? 2 : 1;
        var images = version2 ? UiBlocks.ImagePaths(pages, ui, projectDirectory) : [];
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartObject();
            json.WriteNumber("version", version);
            json.WriteStartArray("pages");
            foreach (var page in pages)
            {
                json.WriteStartObject();
                json.WriteString("id", page.Id);
                json.WriteString("title", page.Title);
                WriteIfSet(json, "description", page.Description);
                WriteIfSet(json, "when", page.When);
                if (page.Card is { } pageCard)
                {
                    json.WriteBoolean("card", pageCard);
                }

                if (page.Buttons is { Count: > 0 })
                {
                    WriteButtons(json, page.Buttons);
                }

                if (page.Blocks is not null)
                {
                    WriteBlocks(json, "blocks", page.Blocks, images, projectDirectory);
                    json.WriteEndObject();
                    continue;
                }

                json.WriteStartArray("fields");
                foreach (var field in page.Fields)
                {
                    WriteField(json, field);
                }

                json.WriteEndArray();
                json.WriteStartArray("actions");
                foreach (var action in page.Actions)
                {
                    json.WriteStartObject();
                    json.WriteString("label", action.Label);
                    json.WriteString("run", action.Run);
                    WriteIfSet(json, "arguments", action.Arguments);
                    json.WriteEndObject();
                }

                json.WriteEndArray();
                json.WriteEndObject();
            }

            json.WriteEndArray();
            if (version2 && ui?.Screens is { Count: > 0 })
            {
                WriteScreens(json, ui, images, projectDirectory);
            }

            if (version2 && FeatureScreen.Needed(features, ui))
            {
                WriteFeatures(json, features!, featureSizes);
            }

            if (version2 && ui?.LaunchCustomized == true)
            {
                // ui.launchAfterInstall as an object: not ticked by default, own text, condition (the path itself is the INSTALLO_LAUNCH_PATH property)
                json.WriteStartObject("launch");
                if (!ui.LaunchChecked)
                {
                    json.WriteBoolean("checked", false);
                }

                WriteIfSet(json, "text", ui.LaunchText);
                WriteIfSet(json, "when", ui.LaunchWhen);
                json.WriteEndObject();
            }

            json.WriteEndObject();
        }

        return stream.ToArray();
    }

    private static void WriteField(Utf8JsonWriter json, FieldSpec field)
    {
        json.WriteStartObject();
        json.WriteString("id", field.Id);
        json.WriteString("label", field.Label);
        json.WriteString("type", char.ToLowerInvariant(field.Type.ToString()[0]) + field.Type.ToString()[1..]);
        if (field.Type != FieldType.Password)
        {
            WriteIfSet(json, "default", field.Default);
        }

        if (field.Required)
        {
            json.WriteBoolean("required", true);
        }

        WriteIfSet(json, "when", field.When);
        if (field.Options is { Count: > 0 })
        {
            json.WriteStartArray("options");
            foreach (var option in field.Options)
            {
                json.WriteStringValue(option);
            }

            json.WriteEndArray();
        }

        WriteIfSet(json, "pattern", field.Pattern);
        if (field.Min is { } min)
        {
            json.WriteNumber("min", min);
        }

        if (field.Max is { } max)
        {
            json.WriteNumber("max", max);
        }

        WriteIfSet(json, "hint", field.Hint);
        json.WriteEndObject();
    }

    private static void WriteIfSet(Utf8JsonWriter json, string name, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            json.WriteString(name, value);
        }
    }
}
