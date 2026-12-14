using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Installo.Core.Build.Ui;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Build;

/// <summary>Diagnostic codes of the custom wizard pages in the builder (INS3050 to INS3069).</summary>
public static class PageBuildCodes
{
    /// <summary>A field or page cannot be used: its id collides with another property, is reserved, or is too long.</summary>
    public const string InvalidPage = "INS3050";

    /// <summary>The fields of a page do not fit in the classic dialog; split the page.</summary>
    public const string PageTooTall = "INS3051";

    /// <summary>The navigation conditions of the pages are longer than the 255 characters a Windows Installer condition allows.</summary>
    public const string ConditionTooLong = "INS3052";

    /// <summary>Warning: the pages are not shown (ui.style none), or page actions run only in the modern UI.</summary>
    public const string PagesNotShown = "INS3053";

    /// <summary>Warning: an action argument refers to a property that no field defines.</summary>
    public const string UnknownPropertyInAction = "INS3054";

    /// <summary>The page definition for the modern UI could not be written.</summary>
    public const string PagesResourceFailed = "INS3055";
}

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

    private static readonly HashSet<string> ReservedPropertyNames = new(StringComparer.Ordinal)
    {
        "INSTALLDIR", "TARGETDIR", "ALLUSERS", "REINSTALL", "REINSTALLMODE", "REMOVE", "ADDLOCAL", "ADDSOURCE", "ADVERTISE",
        "ARPNOMODIFY", "ARPNOREMOVE", "ARPNOREPAIR", "ARPSYSTEMCOMPONENT", "SecureCustomProperties", "MsiHiddenProperties",
    };

    private string? _pagesJsonPath;

    /// <summary>Pages that passed validation, in YAML order.</summary>
    private IReadOnlyList<PageSpec> _pages = [];

    [GeneratedRegex(@"\[(?<name>[A-Z_][A-Z0-9_]*)\]")]
    private static partial Regex ArgumentReference();

    private void BuildPages()
    {
        _pages = [];
        if (_project.Pages.Count == 0)
        {
            return;
        }

        var style = (_project.Ui ?? UiSpec.Default).Style;
        var ok = ValidatePages();
        if (!ok)
        {
            return;
        }

        _pages = _project.Pages;
        foreach (var field in _pages.SelectMany(p => p.Fields))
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
        }

        if (style == UiStyle.None)
        {
            Report(Severity.Warning, PageBuildCodes.PagesNotShown,
                "ui.style is none, so the custom pages are not shown. The fields still exist as properties with their defaults and can be set on the msiexec command line.");
            _pages = [];
            return;
        }

        if (style == UiStyle.Classic && _pages.Any(p => p.Actions.Count > 0))
        {
            Report(Severity.Warning, PageBuildCodes.PagesNotShown,
                "Page actions (test buttons) run only in the modern UI. ui.style is classic, so the buttons are not shown.");
        }

        if (style == UiStyle.Modern)
        {
            WritePagesResource();
        }
    }

    private bool ValidatePages()
    {
        var errors = false;
        var userProperties = new HashSet<string>(_project.Properties.Keys, StringComparer.Ordinal);
        foreach (var page in _project.Pages)
        {
            if (DialogCatalog.PageDialogPrefix.Length + page.Id.Length > 64)
            {
                Report(Severity.Error, PageBuildCodes.InvalidPage, $"Page id '{page.Id}' is too long (at most {64 - DialogCatalog.PageDialogPrefix.Length} characters).");
                errors = true;
            }

            foreach (var field in page.Fields)
            {
                string? problem = null;
                if (field.Id.Length > 40)
                {
                    problem = "is too long (at most 40 characters)";
                }
                else if (ReservedPropertyNames.Contains(field.Id) || field.Id.StartsWith("INSTALLO_", StringComparison.Ordinal))
                {
                    problem = "is reserved by Windows Installer or Installo";
                }
                else if (userProperties.Contains(field.Id))
                {
                    problem = "is also defined in 'properties'. A page field is the property: remove it from 'properties' and use the field's 'default'";
                }

                if (problem is not null)
                {
                    Report(Severity.Error, PageBuildCodes.InvalidPage, $"Field id '{field.Id}' in page '{page.Id}' {problem}.");
                    errors = true;
                }
            }

            if (!PageLayout.Fits(page))
            {
                Report(Severity.Error, PageBuildCodes.PageTooTall,
                    $"Page '{page.Id}' has too many fields for the classic dialog ({PageLayout.Height(page) - PageLayout.RowGap} of {PageLayout.Bottom - PageLayout.Top} units). Split it into two pages (a choice with up to {PageLayout.MaxRadioOptions} options takes one line per option; a longer list is a drop-down).");
                errors = true;
            }

            CheckActionArguments(page);
        }

        if (PageLayout.LongestRouteCondition(_project.Pages) > PageLayout.MaxConditionLength)
        {
            Report(Severity.Error, PageBuildCodes.ConditionTooLong,
                $"The 'when' conditions of the pages are too long to chain: the wizard navigation condition would exceed {PageLayout.MaxConditionLength} characters. Shorten the conditions or use fewer conditional pages.");
            errors = true;
        }

        return !errors;
    }

    private void CheckActionArguments(PageSpec page)
    {
        var known = _project.Pages.SelectMany(p => p.Fields).Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var action in page.Actions.Where(a => a.Arguments is not null))
        {
            foreach (Match reference in ArgumentReference().Matches(action.Arguments!))
            {
                var name = reference.Groups["name"].Value;
                if (!known.Contains(name) && !_project.Properties.ContainsKey(name))
                {
                    Report(Severity.Warning, PageBuildCodes.UnknownPropertyInAction,
                        $"The arguments of action '{action.Label}' on page '{page.Id}' refer to [{name}], which is not a field. It is replaced with the property value at run time (empty when unset).");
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
            File.WriteAllBytes(path, PagesJson(_pages));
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
    internal static byte[] PagesJson(IReadOnlyList<PageSpec> pages)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartObject();
            json.WriteNumber("version", 1);
            json.WriteStartArray("pages");
            foreach (var page in pages)
            {
                json.WriteStartObject();
                json.WriteString("id", page.Id);
                json.WriteString("title", page.Title);
                WriteIfSet(json, "description", page.Description);
                WriteIfSet(json, "when", page.When);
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
