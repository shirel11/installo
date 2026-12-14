using System.Diagnostics;

namespace Installo.Core.Parsing;

/// <summary>Reads tag, commit and branch of the Git repository that contains a folder by running <c>git</c>. Each value is read once.</summary>
internal sealed class GitInfo(string directory)
{
    private readonly Dictionary<string, (string? Value, string? Error)> _cache = [];

    /// <summary>Returns the value of <c>git.&lt;name&gt;</c> (tag, version, commit, shortCommit, branch) or an error text.</summary>
    public (string? Value, string? Error) Get(string name)
    {
        if (_cache.TryGetValue(name, out var cached))
        {
            return cached;
        }

        var result = name switch
        {
            "tag" => Run("describe", "--tags", "--abbrev=0"),
            "version" => StripV(Get("tag")),
            "commit" => Run("rev-parse", "HEAD"),
            "shortCommit" => Run("rev-parse", "--short=7", "HEAD"),
            "branch" => Run("rev-parse", "--abbrev-ref", "HEAD"),
            _ => (null, $"'git.{name}' is not a Git variable. Use git.tag, git.version, git.commit, git.shortCommit or git.branch."),
        };
        _cache[name] = result;
        return result;
    }

    /// <summary>True for the Git variable names this class knows.</summary>
    public static bool IsKnown(string name) => name is "tag" or "version" or "commit" or "shortCommit" or "branch";

    private static (string? Value, string? Error) StripV((string? Value, string? Error) tag) =>
        tag.Value is { } t ? (t.Length > 1 && t[0] is 'v' or 'V' && char.IsDigit(t[1]) ? t[1..] : t, null) : tag;

    private (string? Value, string? Error) Run(params string[] args)
    {
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in args)
        {
            info.ArgumentList.Add(a);
        }

        try
        {
            using var process = Process.Start(info) ?? throw new InvalidOperationException("git did not start.");
            var error = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(20_000))
            {
                process.Kill(true);
                return (null, "git did not finish within 20 seconds.");
            }

            if (process.ExitCode != 0)
            {
                var message = error.GetAwaiter().GetResult().Trim();
                var reason = message.Length > 0 ? message : $"git exited with code {process.ExitCode}";
                return (null, args[0] == "describe" ? $"no Git tag found ({reason})" : reason);
            }

            var value = output.Trim();
            return value.Length == 0 ? (null, "git returned nothing") : (value, null);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return (null, "git could not be started (is Git installed and on PATH?)");
        }
    }
}
