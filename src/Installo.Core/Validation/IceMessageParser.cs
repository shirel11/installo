using Installo.Core.Diagnostics;

namespace Installo.Core.Validation;

/// <summary>Converts the tab separated ICE message format into <see cref="Diagnostic"/> values.</summary>
internal static class IceMessageParser
{
    /// <summary>
    /// Parses fields <c>ICExx, type, description, help URL, table, column, key...</c>.
    /// Returns null when the fields are not an ICE message. Type 3 (info) maps to <see cref="Severity.Info"/>.
    /// </summary>
    internal static Diagnostic? Parse(IReadOnlyList<string> fields)
    {
        if (fields.Count < 3 || !fields[0].StartsWith("ICE", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string code = fields[0].Trim();
        Severity severity = fields[1].Trim() switch
        {
            "0" or "1" => Severity.Error,
            "2" => Severity.Warning,
            _ => Severity.Info,
        };

        string message = fields[2].Trim();
        string table = Field(fields, 4);
        string column = Field(fields, 5);
        if (table.Length > 0)
        {
            string keys = string.Join(", ", fields.Skip(6).Where(k => k.Length > 0));
            string where = column.Length > 0 ? $"{table}.{column}" : table;
            message += keys.Length > 0 ? $" [{where}: {keys}]" : $" [{where}]";
        }

        string url = Field(fields, 3);
        if (url.Length > 0)
        {
            message += " " + url;
        }

        return new Diagnostic(code, severity, message);
    }

    /// <summary>Splits a tab separated ICE message line and parses it.</summary>
    internal static Diagnostic? ParseLine(string line) => Parse(line.Split('\t'));

    private static string Field(IReadOnlyList<string> fields, int index) =>
        index < fields.Count ? fields[index].Trim() : string.Empty;
}
