using System.Text;
using System.Text.Json;
using Installo.Core.Ids;

namespace Installo.Cli.Sandbox;

/// <summary>
/// MSI public properties for the install step of a Sandbox test. Values can be secrets, so they travel as data in
/// <c>properties.json</c> (never in the script text), are never printed, and the file is deleted from the host when the run ends.
/// </summary>
internal static class SandboxProperties
{
    /// <summary>Name of the data file next to the script.</summary>
    public const string FileName = "properties.json";

    /// <summary>Parses <c>NAME=VALUE</c> items. Returns an error message (never containing a value) or null.</summary>
    public static string? Parse(IEnumerable<string> items, out Dictionary<string, string> properties)
    {
        properties = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            var eq = item.IndexOf('=');
            if (eq <= 0)
            {
                return "--property expects NAME=VALUE (the value may be empty).";
            }

            var name = item[..eq];
            if (!MsiPropertyName.IsValidPublic(name))
            {
                return MsiPropertyName.Describe(name);
            }

            if (!properties.TryAdd(name, item[(eq + 1)..]))
            {
                return $"Property {name} was given more than once.";
            }
        }

        return null;
    }

    /// <summary>The JSON object (name to value) the script reads.</summary>
    public static string BuildJson(IReadOnlyDictionary<string, string> properties) => JsonSerializer.Serialize(properties);

    /// <summary>Writes <c>properties.json</c> into the work folder when there are properties.</summary>
    public static void Write(string workFolder, IReadOnlyDictionary<string, string>? properties)
    {
        if (properties is { Count: > 0 })
        {
            File.WriteAllText(Path.Combine(workFolder, FileName), BuildJson(properties), new UTF8Encoding(false));
        }
    }

    /// <summary>Deletes <c>properties.json</c> from the host work folder. Safe when the file or folder is missing.</summary>
    public static void Delete(string workFolder)
    {
        try
        {
            File.Delete(Path.Combine(workFolder, FileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The sandbox script removes its copy too; nothing more to do here.
        }
    }

    /// <summary>
    /// Script function: reads the JSON file and returns <c>' NAME="value"'</c> for each property, with double quotes inside the
    /// value doubled (msiexec style). Returns an empty string when the file does not exist.
    /// </summary>
    public const string ScriptFunctions = """
        function Get-PropertyArguments {
            param([string]$Path)
            $text = ''
            if (-not (Test-Path -LiteralPath $Path)) { return $text }
            $data = Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
            foreach ($p in $data.PSObject.Properties) {
                $text += ' ' + $p.Name + '="' + ([string]$p.Value).Replace('"', '""') + '"'
            }
            return $text
        }
        """;
}
