using System.Text;
using System.Text.Json;

namespace Installo.Studio.Server;

/// <summary>Turns the <c>diagnostics</c> array of an <c>installo/*</c> result into text for a message box.</summary>
internal static class ResultSummary
{
    /// <summary>Counts the errors and lists up to <paramref name="max"/> diagnostics, one per line.</summary>
    public static (int Errors, string Text) Summarize(JsonElement result, int max = 12)
    {
        if (result.ValueKind != JsonValueKind.Object
            || !result.TryGetProperty("diagnostics", out JsonElement list)
            || list.ValueKind != JsonValueKind.Array)
        {
            return (0, string.Empty);
        }

        int errors = 0;
        int shown = 0;
        int total = 0;
        var sb = new StringBuilder();
        foreach (JsonElement d in list.EnumerateArray())
        {
            total++;
            string severity = d.TryGetProperty("severity", out JsonElement s) ? s.GetString() ?? "info" : "info";
            if (severity == "error")
            {
                errors++;
            }

            if (shown >= max)
            {
                continue;
            }

            shown++;
            string code = d.TryGetProperty("code", out JsonElement c) ? c.GetString() ?? string.Empty : string.Empty;
            string message = d.TryGetProperty("message", out JsonElement m) ? m.GetString() ?? string.Empty : string.Empty;
            string where = d.TryGetProperty("line", out JsonElement l) && l.ValueKind == JsonValueKind.Number ? $" (line {l.GetInt32()})" : string.Empty;
            sb.AppendLine($"{severity} {code}{where}: {message}");
        }

        if (total > shown)
        {
            sb.AppendLine($"... and {total - shown} more.");
        }

        return (errors, sb.ToString().TrimEnd());
    }
}
