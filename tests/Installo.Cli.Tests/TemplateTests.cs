using System.Text.Json;
using System.Text.RegularExpressions;
using Installo.Core.Authoring;
using Installo.Core.Parsing;

namespace Installo.Cli.Tests;

public sealed class TemplateTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-tpl-" + Guid.NewGuid().ToString("N"));

    public TemplateTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static async Task<(int Code, string Out, string Err)> Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = await Program.RunAsync(args, o, e, false, _ => null);
        return (code, o.ToString(), e.ToString());
    }

    public static TheoryData<string> Names()
    {
        var data = new TheoryData<string>();
        foreach (var (name, _) in ProjectTemplates.All)
            data.Add(name);
        return data;
    }

    [Theory]
    [MemberData(nameof(Names))]
    public async Task Every_template_generates_yaml_without_errors(string template)
    {
        var dir = Path.Combine(_dir, template);
        var init = await Run("init", "--template", template, "--dir", dir, "--name", "Demo App", "--manufacturer", "Acme \"Co\"");
        Assert.Equal(0, init.Code);

        var file = Path.Combine(dir, "installo.yaml");
        var text = File.ReadAllText(file);
        Assert.DoesNotContain("{{", text);
        Assert.DoesNotContain('\u2014', text);
        Assert.DoesNotContain('\u2013', text);

        var parse = ProjectParser.ParseFile(file);
        Assert.False(parse.HasErrors, string.Join("; ", parse.Diagnostics.Select(d => d.Message)));
        var lint = await Run("lint", file);
        Assert.Equal(0, lint.Code);
    }

    [Fact]
    public async Task List_templates_prints_every_name()
    {
        var r = await Run("init", "--list-templates");
        Assert.Equal(0, r.Code);
        foreach (var (name, _) in ProjectTemplates.All)
            Assert.Contains(name, r.Out);
    }

    [Fact]
    public async Task Unknown_template_fails()
    {
        var r = await Run("init", "--template", "nope", "--dir", _dir);
        Assert.Equal(1, r.Code);
        Assert.Contains("unknown template", r.Err);
    }

    [Fact]
    public async Task Exe_option_is_used_in_the_template()
    {
        await Run("init", "--template", "wpf", "--dir", _dir, "--exe", "Tool.exe");
        Assert.Contains("target: Tool.exe", File.ReadAllText(Path.Combine(_dir, "installo.yaml")));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Installo.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    [Fact]
    public void Azure_devops_task_json_is_valid_and_matches_the_github_action()
    {
        var root = RepoRoot();
        var taskPath = Path.Combine(root, "ci", "azure-devops", "InstalloBuildV1", "task.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(taskPath));
        var task = doc.RootElement;

        Assert.True(Guid.TryParse(task.GetProperty("id").GetString(), out var id));
        Assert.NotEqual(Guid.Empty, id);
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(taskPath)!,
            task.GetProperty("execution").GetProperty("PowerShell3").GetProperty("target").GetString()!)));

        var taskInputs = task.GetProperty("inputs").EnumerateArray()
            .Select(i => i.GetProperty("name").GetString()!).ToHashSet();

        var action = File.ReadAllText(Path.Combine(root, ".github", "actions", "installo-build", "action.yml"));
        var inputsBlock = action[action.IndexOf("\ninputs:", StringComparison.Ordinal)..action.IndexOf("\noutputs:", StringComparison.Ordinal)];
        foreach (Match m in Regex.Matches(inputsBlock, @"^  ([a-z][a-z-]*):\s*$", RegexOptions.Multiline))
        {
            var kebab = m.Groups[1].Value;
            if (kebab == "dotnet-version")
                continue; // the task expects UseDotNet@2 instead
            var camel = Regex.Replace(kebab, "-([a-z])", x => x.Groups[1].Value.ToUpperInvariant());
            Assert.Contains(camel, taskInputs);
        }

        using var vss = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "ci", "azure-devops", "vss-extension.json")));
        Assert.Equal(1, vss.RootElement.GetProperty("manifestVersion").GetInt32());
    }
}
