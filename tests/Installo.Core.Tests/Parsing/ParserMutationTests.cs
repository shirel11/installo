using System.Text;
using Installo.Core.Diagnostics;
using Installo.Core.Parsing;
using Installo.Core.Tests.Samples;

namespace Installo.Core.Tests.Parsing;

/// <summary>
/// Seeded mutation tests (PLAN.md section 11: fuzzing of the parser). Every sample YAML is damaged in random but reproducible
/// ways; the parser must never throw and every problem it reports must point at a place in the file.
/// Aliases are only injected for scalar anchors: recursive anchors are covered separately in ParserHostileInputTests.
/// </summary>
public sealed class ParserMutationTests
{
    private const int MutantsPerSample = 120;

    private static readonly string FakePath = Path.Combine(Path.GetTempPath(), "installo-mutation-no-such-dir", "installo.yaml");

    private static readonly ParseOptions Options = new() { Lenient = true, GetEnvironmentVariable = _ => "x" };

    private static readonly string[] OddValues =
    [
        "99999999999999999999999999", "-2147483649", "2147483648", "1e400", "NaN", ".inf", "0x7fffffffffffffff",
        "\"\\uD800\"", "\"\\0\"", "\u202Egnp.exe", "\U0001F4A5\U0001F4A5", "e\u0301\u0301\u0301", "\u05E9\u05DC\u05D5\u05DD", "\uFEFF", "\u2028x",
        "${", "${}", "${a}", "$${x}", "${env:}", "${text:}", "${asset:nope}", "[unclosed", "{a: ", "|", ">", "!!binary x", "? x", "~", "null", "\"\"", "''",
        "..\\..\\..\\x", "C:\\", "*", "<<", "[]", "{}", "[[[[[[[[[[]]]]]]]]]]",
    ];

    public static TheoryData<string> Samples()
    {
        var data = new TheoryData<string>();
        foreach (var sample in SampleSet.Discover())
        {
            data.Add(sample);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void MutatedSampleNeverThrowsAndReportsLocatedDiagnostics(string sample)
    {
        var yaml = File.ReadAllText(Path.Combine(SampleSet.SamplesDirectory, sample.Replace('/', '\\')));
        var baseSeed = StableSeed(sample);
        for (var i = 0; i < MutantsPerSample; i++)
        {
            var seed = baseSeed + i;
            var random = new Random(seed);
            var lines = yaml.ReplaceLineEndings("\n").Split('\n').ToList();
            var steps = 1 + random.Next(3);
            for (var s = 0; s < steps; s++)
            {
                Mutate(lines, random);
            }

            Check(string.Join('\n', lines), $"sample {sample}, seed {seed}");
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("\0")]
    [InlineData("- a\n- b")]
    [InlineData("just text")]
    [InlineData("a: [1, 2")]
    [InlineData("a: &x 1\nb: *y")]
    [InlineData("product: 1\nfiles: 2")]
    [InlineData("? [a]\n: b")]
    [InlineData("---\n---\n")]
    [InlineData("a: 1\na: 2")]
    public void BrokenDocumentReportsAnErrorWithALocation(string yaml)
    {
        var result = ProjectParser.Parse(yaml, FakePath, Options);
        Assert.Null(result.Project);
        Assert.True(result.HasErrors);
        AssertLocated(result.Diagnostics, yaml);
    }

    private static void Check(string yaml, string context)
    {
        ParseResult result;
        try
        {
            result = ProjectParser.Parse(yaml, FakePath, Options);
        }
        catch (Exception ex)
        {
            Assert.Fail($"Parser threw for {context}: {ex}{Environment.NewLine}---{Environment.NewLine}{yaml}");
            return;
        }

        if (result.Project is null)
        {
            Assert.True(result.HasErrors, $"No project and no error for {context}:{Environment.NewLine}{yaml}");
        }

        AssertLocated(result.Diagnostics, context);
    }

    private static void AssertLocated(IReadOnlyList<Diagnostic> diagnostics, string context)
    {
        foreach (var d in diagnostics)
        {
            Assert.True(d.Location is { Line: >= 1, Column: >= 1 }, $"{d.Code} without a location ({context}): {d.Message}");
        }
    }

    // string.GetHashCode differs between runs, so the seed is computed here (FNV-1a).
    private static int StableSeed(string text)
    {
        var hash = 2166136261;
        foreach (var c in text)
        {
            hash = (hash ^ c) * 16777619;
        }

        return (int)(hash & 0x3FFFFFFF);
    }

    private static void Mutate(List<string> lines, Random random)
    {
        var index = PickLine(lines, random);
        var line = lines[index];
        var indent = line.Length - line.TrimStart(' ').Length;
        var colon = line.IndexOf(": ", StringComparison.Ordinal);
        var odd = OddValues[random.Next(OddValues.Length)];
        switch (random.Next(13))
        {
            case 0:
                if (lines.Count > 1)
                {
                    lines.RemoveAt(index);
                }

                break;
            case 1:
                lines.Insert(index, line); // a duplicated key or list item
                break;
            case 2:
                lines[index] = new string(' ', Math.Max(0, indent + random.Next(-4, 5))) + line.TrimStart(' ');
                break;
            case 3 when colon >= 0:
                lines[index] = line[..colon] + ": [" + line[(colon + 2)..] + ", x]";
                break;
            case 4 when colon >= 0:
                lines[index] = line[..colon] + ": {x: " + line[(colon + 2)..] + "}";
                break;
            case 5 when colon >= 0:
                lines[index] = line[..colon] + ": " + odd;
                break;
            case 6:
                InjectAlias(lines, random);
                break;
            case 7:
                lines[index] = line.Insert(random.Next(line.Length + 1), odd);
                break;
            case 8:
                (lines[index], lines[PickLine(lines, random)]) = (lines[PickLine(lines, random)], line);
                break;
            case 9:
                lines.RemoveRange(index + 1, lines.Count - index - 1); // truncated file
                lines[index] = line[..random.Next(line.Length + 1)];
                break;
            case 10:
                lines[index] = "\t" + line;
                break;
            case 11:
                lines.Insert(index, new string(' ', indent) + (random.Next(2) == 0 ? "zzz: 1" : "- zzz"));
                break;
            default:
                var key = line.TrimStart(' ', '-');
                var end = key.IndexOf(':');
                if (end > 0)
                {
                    lines[index] = line.Replace(key[..end], key[..end] + "x", StringComparison.Ordinal);
                }

                break;
        }
    }

    private static int PickLine(List<string> lines, Random random)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var i = random.Next(lines.Count);
            var t = lines[i].Trim();
            if (t.Length > 0 && !t.StartsWith('#'))
            {
                return i;
            }
        }

        return random.Next(lines.Count);
    }

    // Anchors a plain scalar value and uses the alias as the value of a later key.
    private static void InjectAlias(List<string> lines, Random random)
    {
        var scalars = new List<int>();
        for (var i = 0; i < lines.Count; i++)
        {
            var colon = lines[i].IndexOf(": ", StringComparison.Ordinal);
            if (colon >= 0 && !lines[i].TrimStart().StartsWith('#') && colon + 2 < lines[i].Length
                && lines[i][colon + 2] is not ('[' or '{' or '&' or '*' or '|' or '>' or ' '))
            {
                scalars.Add(i);
            }
        }

        if (scalars.Count < 2)
        {
            return;
        }

        var source = scalars[random.Next(scalars.Count - 1)];
        var target = scalars[random.Next(scalars.IndexOf(source) + 1, scalars.Count)];
        var name = new StringBuilder("m").Append(source).ToString();
        lines[source] = lines[source].Insert(lines[source].IndexOf(": ", StringComparison.Ordinal) + 2, "&" + name + " ");
        var at = lines[target].IndexOf(": ", StringComparison.Ordinal);
        lines[target] = lines[target][..at] + ": *" + name;
    }
}
