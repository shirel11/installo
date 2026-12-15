using System.Text;
using Installo.Core.Build.CustomActions;
using Installo.Core.Build.EmbeddedUi;
using Installo.Core.Bundle;
using Installo.Core.Diagnostics;
using Installo.Core.Parsing;
using Installo.Core.Pipeline;

namespace Installo.MsBuild.Host;

/// <summary>
/// Out-of-process build host for the MSBuild task. It reads <c>key=value</c> lines from an arguments file, runs
/// <see cref="BuildPipeline"/> and writes a tab separated line protocol to stdout (see <see cref="Protocol"/>).
/// Exit code 0 = built, 1 = build errors (reported as diagnostics), 2 = unexpected failure.
/// </summary>
public static class Program
{
    /// <summary>Entry point: <c>Installo.MsBuild.Host.exe &lt;argsfile&gt;</c>.</summary>
    public static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args.Length != 1 || !File.Exists(args[0]))
        {
            Console.Error.WriteLine("usage: Installo.MsBuild.Host <argsfile>");
            return 2;
        }

        try
        {
            var values = ReadArguments(args[0]);
            ApplyNativeDirectory(values.GetValueOrDefault("NativeDirectory"));
            var result = BuildPipeline.Run(ToOptions(values));
            foreach (var d in result.Diagnostics)
                Protocol.WriteDiagnostic(Console.Out, d);
            if (result.NotImplementedMessage is not null)
                Protocol.WriteDiagnostic(Console.Out, new Diagnostic(Installo.Core.Build.BuildCodes.InternalError, Severity.Error, "Not implemented yet: " + result.NotImplementedMessage));
            if (result.MsiPath is not null)
                Protocol.WriteResult(Console.Out, "msi", result.MsiPath);
            if (result.BundlePath is not null)
                Protocol.WriteResult(Console.Out, "bundle", result.BundlePath);
            foreach (var file in result.OutputFiles.Where(f => f != result.BundlePath))
                Protocol.WriteResult(Console.Out, "file", file);
            Protocol.WriteResult(Console.Out, "ok", result.Succeeded ? "true" : "false");
            return result.Succeeded ? 0 : 1;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Protocol.WriteDiagnostic(Console.Out, new Diagnostic(Installo.Core.Build.BuildCodes.InternalError, Severity.Error, "Unexpected failure in the Installo build host: " + ex));
            Protocol.WriteResult(Console.Out, "ok", "false");
            return 2;
        }
    }

    private static Dictionary<string, string> ReadArguments(string path)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
        {
            var eq = line.IndexOf('=', StringComparison.Ordinal);
            if (eq > 0)
                values[line[..eq]] = line[(eq + 1)..];
        }

        return values;
    }

    // The same variables the locators already read, so no extra setup is needed: a given folder holds x86, x64 and arm64 subfolders.
    private static void ApplyNativeDirectory(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            return;
        Environment.SetEnvironmentVariable(EmbeddedUiLocator.DllDirectoryVariable, directory);
        Environment.SetEnvironmentVariable(BootstrapperLocator.DirectoryVariable, directory);
        Environment.SetEnvironmentVariable(NativeCustomActions.DllDirectoryVariable, directory);
    }

    private static Dictionary<string, string>? Variables(string? text)
    {
        if (text is null)
            return null;
        var error = ParseOptions.TryParseAssignments(text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), out var values);
        return error is null ? values : throw new InvalidOperationException("InstalloVariables: " + error);
    }

    private static BuildPipelineOptions ToOptions(Dictionary<string, string> v)
    {
        string? Text(string key) => v.TryGetValue(key, out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
        bool Flag(string key, bool fallback) => Text(key) is { } s ? string.Equals(s, "true", StringComparison.OrdinalIgnoreCase) : fallback;

        var signing = new SigningOverrides
        {
            Provider = Text("SigningProvider"),
            Thumbprint = Text("CertificateThumbprint"),
            PfxFile = Text("PfxFile"),
            PfxPasswordEnvVar = Text("PfxPasswordEnvVar"),
            TimestampUrl = Text("TimestampUrl"),
        };

        return new BuildPipelineOptions(Text("Yaml") ?? throw new InvalidOperationException("The Yaml argument is required."))
        {
            OutputPath = Text("OutputPath"),
            OutputDirectory = Text("OutputDirectory"),
            IntermediateDirectory = Text("IntermediateDirectory"),
            Validate = Flag("Validate", true),
            WarningsAsErrors = Flag("WarningsAsErrors", false),
            WarningsAsErrorCodes = (Text("WarningsAsErrorCodes") ?? "").Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            Sign = Flag("Sign", true),
            SigningOverrides = signing.IsEmpty ? null : signing,
            WriteOutputs = Flag("WriteOutputs", true),
            BaselinePath = Text("Baseline"),
            Profile = Text("Profile"),
            Variables = Variables(Text("Variables")),
            SourceRoot = Text("SourceRoot"),
            VersionOverride = Text("VersionOverride"),
            DefaultVersion = Text("DefaultVersion"),
            Progress = line => Protocol.WriteProgress(Console.Out, line),
        };
    }
}
