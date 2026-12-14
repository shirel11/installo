using System.Globalization;
using System.Text;
using Installo.Core.Diagnostics;

namespace Installo.MsBuild.Host;

/// <summary>
/// The line protocol between the host and the MSBuild task. One record per line, fields separated by a tab,
/// with backslash, tab and line breaks escaped as <c>\\</c>, <c>\t</c>, <c>\n</c> and <c>\r</c>:
/// <c>P text</c> (progress), <c>D severity code file line column message</c> (diagnostic) and <c>R key value</c> (result).
/// </summary>
internal static class Protocol
{
    public static void WriteProgress(TextWriter writer, string text) => writer.WriteLine("P\t" + Escape(text));

    public static void WriteResult(TextWriter writer, string key, string value) => writer.WriteLine($"R\t{key}\t{Escape(value)}");

    public static void WriteDiagnostic(TextWriter writer, Diagnostic d)
    {
        var l = d.Location;
        writer.WriteLine(string.Join('\t',
            "D",
            d.Severity.ToString().ToLowerInvariant(),
            d.Code,
            l is null ? "" : Escape(l.File),
            l is null ? "" : l.Line.ToString(CultureInfo.InvariantCulture),
            l is null ? "" : l.Column.ToString(CultureInfo.InvariantCulture),
            Escape(d.Message)));
    }

    private static string Escape(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            sb.Append(c switch
            {
                '\\' => "\\\\",
                '\t' => "\\t",
                '\n' => "\\n",
                '\r' => "\\r",
                _ => c.ToString(),
            });
        }

        return sb.ToString();
    }
}
