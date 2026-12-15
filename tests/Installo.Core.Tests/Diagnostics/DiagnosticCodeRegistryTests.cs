using System.Reflection;
using System.Text.RegularExpressions;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Diagnostics;

/// <summary>Keeps the diagnostic code constants in Installo.Core and docs/diagnostics.md in step.</summary>
public sealed partial class DiagnosticCodeRegistryTests
{
    [GeneratedRegex(@"^INS\d{4}$")]
    private static partial Regex CodePattern();

    // A documented code is the first cell of a table row, optionally preceded by an anchor.
    [GeneratedRegex(@"^\|\s*(?:<a id=""[^""]*""></a>)?`(INS\d{4})`", RegexOptions.Multiline)]
    private static partial Regex DocRow();

    [Fact]
    public void Constants_are_unique_and_match_docs_diagnostics()
    {
        var declared = typeof(ParseCodes).Assembly.GetTypes()
            .Where(t => t.IsAbstract && t.IsSealed && t.Name.EndsWith("Codes", StringComparison.Ordinal))
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .Where(f => f.IsLiteral && f.FieldType == typeof(string) && CodePattern().IsMatch((string)f.GetRawConstantValue()!))
                .Select(f => (Code: (string)f.GetRawConstantValue()!, Name: $"{t.Name}.{f.Name}")))
            .ToList();

        var duplicates = declared.GroupBy(d => d.Code).Where(g => g.Count() > 1)
            .Select(g => $"{g.Key}: {string.Join(", ", g.Select(d => d.Name))}").Order().ToList();

        var documented = DocRow().Matches(File.ReadAllText(FindDocs())).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        var declaredCodes = declared.Select(d => d.Code).ToHashSet(StringComparer.Ordinal);

        var undocumented = declared.Where(d => !documented.Contains(d.Code)).Select(d => $"{d.Code} ({d.Name})").Order().ToList();
        var unknown = documented.Where(c => !declaredCodes.Contains(c)).Order().ToList();

        var problems = new List<string>();
        problems.AddRange(duplicates.Select(d => "Declared by more than one constant: " + d));
        problems.AddRange(undocumented.Select(d => "Missing from docs/diagnostics.md: " + d));
        problems.AddRange(unknown.Select(c => "In docs/diagnostics.md but no constant declares it: " + c));
        Assert.True(problems.Count == 0, Environment.NewLine + string.Join(Environment.NewLine, problems));
    }

    private static string FindDocs()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "docs", "diagnostics.md");
            if (File.Exists(path))
            {
                return path;
            }
        }

        throw new FileNotFoundException("docs/diagnostics.md was not found above " + AppContext.BaseDirectory);
    }
}
