using System.Diagnostics;
using System.Text;

namespace Installo.MsBuild.Tests;

/// <summary>Outcome of one <c>dotnet</c> or <c>MSBuild.exe</c> run.</summary>
/// <param name="ExitCode">Process exit code.</param>
/// <param name="Output">Standard output and error, interleaved.</param>
public sealed record RunResult(int ExitCode, string Output);

/// <summary>
/// Packs <c>Installo.Build</c> and <c>Installo.Sdk</c> once into a local feed under the temp folder, and gives every test an isolated
/// workspace (own NuGet package folder, own nuget.config with the local feed plus nuget.org). Nothing is installed globally.
/// </summary>
public sealed class PackageFixture : IDisposable
{
    /// <summary>Version of the packed packages.</summary>
    public const string PackageVersion = "1.0.0";

    /// <summary>Visual Studio's MSBuild, used to prove the task also loads in .NET Framework MSBuild.</summary>
    public const string VisualStudioMsBuild = @"C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "installo-msbuild-tests-" + Guid.NewGuid().ToString("N"));

    /// <summary>Folder that holds the packed .nupkg files.</summary>
    public string Feed => Path.Combine(_root, "feed");

    /// <summary>Packs both packages. Fails the test run when packing fails.</summary>
    public PackageFixture()
    {
        Directory.CreateDirectory(Feed);
        var repo = FindRepositoryRoot();
        foreach (var project in new[] { @"src\Installo.MsBuild\Installo.MsBuild.csproj", @"src\Installo.MsBuild\Sdk\Installo.Sdk.csproj" })
        {
            var result = Run(repo, "dotnet", $"pack \"{Path.Combine(repo, project)}\" -c Release -o \"{Feed}\" -p:Version={PackageVersion} -nodeReuse:false -p:UseSharedCompilation=false", null);
            if (result.ExitCode != 0)
                throw new InvalidOperationException($"dotnet pack failed for {project}:\n{result.Output}");
        }
    }

    /// <summary>Creates an empty workspace with a nuget.config that points at the local feed and nuget.org.</summary>
    /// <returns>The workspace.</returns>
    public Workspace CreateWorkspace()
    {
        var dir = Path.Combine(_root, "w" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "nuget.config"), $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <clear />
                <add key="local" value="{Feed}" />
                <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
              </packageSources>
            </configuration>
            """);
        return new Workspace(dir, Path.Combine(dir, ".pkgs"));
    }

    /// <summary>Deletes the temp folder.</summary>
    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A lingering build node may still hold a file; the OS temp cleanup takes it.
        }
    }

    /// <summary>Runs a process with an isolated NuGet cache and without MSBuild node reuse or build servers.</summary>
    /// <param name="workingDirectory">Working folder.</param>
    /// <param name="fileName">Executable.</param>
    /// <param name="arguments">Arguments.</param>
    /// <param name="packagesFolder">Isolated NuGet package folder, or null to leave the default.</param>
    /// <returns>Exit code and combined output.</returns>
    public static RunResult Run(string workingDirectory, string fileName, string arguments, string? packagesFolder)
    {
        var info = new ProcessStartInfo(fileName, arguments)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var name in info.Environment.Keys.Where(k => k.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase)).ToList())
            info.Environment.Remove(name);
        info.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        info.Environment["DOTNET_NOLOGO"] = "1";
        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.Environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";
        if (packagesFolder is not null)
            info.Environment["NUGET_PACKAGES"] = packagesFolder;

        using var process = new Process { StartInfo = info };
        var output = new StringBuilder();
        var gate = new object();
        void Append(object _, DataReceivedEventArgs e)
        {
            if (e.Data is null)
                return;
            lock (gate)
                output.AppendLine(e.Data);
        }

        process.OutputDataReceived += Append;
        process.ErrorDataReceived += Append;
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        if (!process.WaitFor(TimeSpan.FromMinutes(8)))
            throw new TimeoutException($"{fileName} {arguments} did not finish.\n{output}");
        return new RunResult(process.ExitCode, output.ToString());
    }

    private static string FindRepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Installo.slnx")))
                return dir.FullName;
        }

        throw new InvalidOperationException("Installo.slnx was not found above " + AppContext.BaseDirectory);
    }
}

internal static class ProcessExtensions
{
    // WaitForExit(int) also waits for the redirected streams to drain, so the output is complete when it returns true.
    public static bool WaitFor(this Process process, TimeSpan timeout)
    {
        if (!process.WaitForExit(timeout))
        {
            process.Kill(entireProcessTree: true);
            return false;
        }

        process.WaitForExit();
        return true;
    }
}

/// <summary>One isolated test workspace.</summary>
/// <param name="Directory">Folder that holds the test projects and nuget.config.</param>
/// <param name="Packages">NuGet package folder used by every run in this workspace.</param>
public sealed record Workspace(string Directory, string Packages)
{
    /// <summary>Runs <c>dotnet</c> in <paramref name="subfolder"/>.</summary>
    /// <param name="subfolder">Folder relative to the workspace.</param>
    /// <param name="arguments">Arguments.</param>
    /// <returns>Exit code and output.</returns>
    public RunResult Dotnet(string subfolder, string arguments) =>
        PackageFixture.Run(Path.Combine(Directory, subfolder), "dotnet", arguments + " -nodeReuse:false -p:UseSharedCompilation=false", Packages);

    /// <summary>Runs Visual Studio's MSBuild.exe in <paramref name="subfolder"/>.</summary>
    /// <param name="subfolder">Folder relative to the workspace.</param>
    /// <param name="arguments">Arguments.</param>
    /// <returns>Exit code and output.</returns>
    public RunResult MsBuildExe(string subfolder, string arguments) =>
        PackageFixture.Run(Path.Combine(Directory, subfolder), PackageFixture.VisualStudioMsBuild, arguments + " -nodeReuse:false -nologo -p:UseSharedCompilation=false", Packages);

    /// <summary>Writes a file below the workspace, creating folders.</summary>
    /// <param name="relativePath">Path relative to the workspace.</param>
    /// <param name="content">File content.</param>
    public void Write(string relativePath, string content)
    {
        var path = Path.Combine(Directory, relativePath);
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content.Replace("\r\n", "\n"));
    }

    /// <summary>Full path below the workspace.</summary>
    /// <param name="relativePath">Path relative to the workspace.</param>
    /// <returns>The full path.</returns>
    public string FullPath(string relativePath) => Path.Combine(Directory, relativePath);
}
