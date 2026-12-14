using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace Installo.MsBuild
{
    /// <summary>
    /// Builds an MSI (and optional bundle and deployment outputs) from an <c>installo.yaml</c> file.
    /// It runs the packaged build host out of process, so it works the same in Visual Studio's MSBuild and in <c>dotnet build</c>,
    /// and maps every Installo diagnostic to an MSBuild error or warning with file, line, column and code.
    /// </summary>
    public sealed class InstalloBuild : Task, ICancelableTask
    {
        private const string NotWindowsCode = "INS3101";
        private const string HostMissingCode = "INS3102";
        private const string HostFailedCode = "INS3099";

        private readonly object _gate = new object();
        private Process? _process;
        private bool _cancelled;

        /// <summary>The installo.yaml file.</summary>
        [Required]
        public string ProjectFile { get; set; } = "";

        /// <summary>Folder that contains <c>Installo.MsBuild.Host.exe</c> (the package's <c>tools\host</c> folder).</summary>
        [Required]
        public string HostDirectory { get; set; } = "";

        /// <summary>Folder that relative file sources resolve against first (for example the publish folder).</summary>
        public string? SourceRoot { get; set; }

        /// <summary>Product version that always wins over the YAML.</summary>
        public string? Version { get; set; }

        /// <summary>Product version used when the YAML says <c>from-assembly</c> (the project <c>Version</c>).</summary>
        public string? DefaultVersion { get; set; }

        /// <summary>MSI path. Default: <c>out\name-version-platform.msi</c> next to the YAML file.</summary>
        public string? OutputPath { get; set; }

        /// <summary>Folder for the MSI when OutputPath is not set; the file is named name-version-platform.msi.</summary>
        public string? OutputDirectory { get; set; }

        /// <summary>Intermediate folder. Default: <c>obj\installo</c> next to the YAML file.</summary>
        public string? IntermediateDirectory { get; set; }

        /// <summary>Skip ICE validation when true.</summary>
        public bool SkipIce { get; set; }

        /// <summary>Report every warning as an error.</summary>
        public bool TreatWarningsAsErrors { get; set; }

        /// <summary>Semicolon separated warning codes to report as errors.</summary>
        public string? WarningsAsErrors { get; set; }

        /// <summary>False turns signing off even when the YAML has a <c>signing</c> section.</summary>
        public bool Sign { get; set; } = true;

        /// <summary>Signing provider override: certificateStore, pfxFile, azureArtifactSigning or command.</summary>
        public string? SigningProvider { get; set; }

        /// <summary>Certificate thumbprint override.</summary>
        public string? CertificateThumbprint { get; set; }

        /// <summary>PFX file override.</summary>
        public string? PfxFile { get; set; }

        /// <summary>Name of the environment variable that holds the PFX password. A password itself is never accepted.</summary>
        public string? PfxPasswordEnvVar { get; set; }

        /// <summary>RFC 3161 timestamp server override.</summary>
        public string? TimestampUrl { get; set; }

        /// <summary>Previous MSI for the Upgrade Guard.</summary>
        public string? Baseline { get; set; }

        /// <summary>Build profile: a name under <c>profiles</c> in the YAML whose variable values apply.</summary>
        public string? Profile { get; set; }

        /// <summary>Variable values that win over the profile, as <c>name=value</c> items separated by semicolons.</summary>
        public string? Variables { get; set; }

        /// <summary>False skips the Intune, winget and guide outputs.</summary>
        public bool WriteOutputs { get; set; } = true;

        /// <summary>Folder with x86, x64 and arm64 subfolders of native assets; overrides the packaged ones.</summary>
        public string? NativeDirectory { get; set; }

        /// <summary>The MSI that was built.</summary>
        [Output]
        public string? MsiPath { get; set; }

        /// <summary>The setup.exe bundle, when the project has prerequisites.</summary>
        [Output]
        public string? BundlePath { get; set; }

        /// <summary>The bundle and every deployment output file that was written.</summary>
        [Output]
        public ITaskItem[] OutputFiles { get; set; } = Array.Empty<ITaskItem>();

        /// <inheritdoc />
        public void Cancel()
        {
            lock (_gate)
            {
                _cancelled = true;
                try
                {
                    _process?.Kill();
                }
                catch (InvalidOperationException)
                {
                }
            }
        }

        /// <inheritdoc />
        public override bool Execute()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                Log.LogError(null, NotWindowsCode, null, ProjectFile, 0, 0, 0, 0,
                    "Installo builds MSI packages through msi.dll and cabinet.dll, which exist only on Windows. Build the installer on a Windows machine or agent.");
                return false;
            }

            var hostExe = Path.Combine(HostDirectory, "Installo.MsBuild.Host.exe");
            var hostDll = Path.Combine(HostDirectory, "Installo.MsBuild.Host.dll");
            if (!File.Exists(hostExe) && !File.Exists(hostDll))
            {
                Log.LogError(null, HostMissingCode, null, ProjectFile, 0, 0, 0, 0,
                    "The Installo build host was not found in '" + HostDirectory + "'. Reinstall the Installo.Build package.");
                return false;
            }

            var argsFile = Path.Combine(Path.GetTempPath(), "installo-" + Guid.NewGuid().ToString("N") + ".args");
            try
            {
                File.WriteAllLines(argsFile, BuildArguments(), new UTF8Encoding(false));
                return RunHost(hostExe, hostDll, argsFile);
            }
            finally
            {
                try
                {
                    File.Delete(argsFile);
                }
                catch (IOException)
                {
                }
            }
        }

        private IEnumerable<string> BuildArguments()
        {
            yield return "Yaml=" + Path.GetFullPath(ProjectFile);
            yield return "SourceRoot=" + SourceRoot;
            yield return "VersionOverride=" + Version;
            yield return "DefaultVersion=" + DefaultVersion;
            yield return "OutputPath=" + OutputPath;
            yield return "OutputDirectory=" + OutputDirectory;
            yield return "IntermediateDirectory=" + IntermediateDirectory;
            yield return "Validate=" + (SkipIce ? "false" : "true");
            yield return "WarningsAsErrors=" + (TreatWarningsAsErrors ? "true" : "false");
            yield return "WarningsAsErrorCodes=" + WarningsAsErrors;
            yield return "Sign=" + (Sign ? "true" : "false");
            yield return "SigningProvider=" + SigningProvider;
            yield return "CertificateThumbprint=" + CertificateThumbprint;
            yield return "PfxFile=" + PfxFile;
            yield return "PfxPasswordEnvVar=" + PfxPasswordEnvVar;
            yield return "TimestampUrl=" + TimestampUrl;
            yield return "Baseline=" + Baseline;
            yield return "Profile=" + Profile;
            yield return "Variables=" + Variables;
            yield return "WriteOutputs=" + (WriteOutputs ? "true" : "false");
            yield return "NativeDirectory=" + NativeDirectory;
        }

        private bool RunHost(string hostExe, string hostDll, string argsFile)
        {
            // Prefer the dotnet that runs this build (set by the .NET SDK) so the host sees the same runtimes; fall back to the apphost.
            var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
            var useDotnet = !string.IsNullOrEmpty(dotnet) && File.Exists(dotnet) && File.Exists(hostDll);
            var info = new ProcessStartInfo
            {
                FileName = useDotnet ? dotnet! : hostExe,
                Arguments = (useDotnet ? "\"" + hostDll + "\" " : "") + "\"" + argsFile + "\"",
                WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(ProjectFile)) ?? HostDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };

            var stderr = new StringBuilder();
            var succeeded = false;
            var files = new List<ITaskItem>();
            using (var process = new Process { StartInfo = info })
            {
                process.OutputDataReceived += (_, e) =>
                {
                    if (e.Data is { Length: > 0 })
                        HandleLine(e.Data, files, ref succeeded);
                };
                process.ErrorDataReceived += (_, e) =>
                {
                    if (e.Data != null)
                        stderr.AppendLine(e.Data);
                };

                try
                {
                    lock (_gate)
                    {
                        if (_cancelled)
                            return false;
                        process.Start();
                        _process = process;
                    }
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
                {
                    Log.LogError(null, HostMissingCode, null, ProjectFile, 0, 0, 0, 0,
                        "The Installo build host could not be started (" + ex.Message + "). It needs the .NET 10 runtime (or newer).");
                    return false;
                }

                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                process.WaitForExit();
                process.WaitForExit(); // flushes the asynchronous readers
                lock (_gate)
                {
                    _process = null;
                }

                if (_cancelled)
                    return false;
                if (process.ExitCode >= 2 && stderr.Length > 0)
                {
                    Log.LogError(null, HostFailedCode, null, ProjectFile, 0, 0, 0, 0,
                        "The Installo build host failed (exit code " + process.ExitCode.ToString(CultureInfo.InvariantCulture) + "): " + stderr.ToString().Trim());
                    succeeded = false;
                }
            }

            OutputFiles = files.ToArray();
            return succeeded && !Log.HasLoggedErrors;
        }

        private void HandleLine(string line, List<ITaskItem> files, ref bool succeeded)
        {
            var parts = line.Split('\t');
            switch (parts[0])
            {
                case "P" when parts.Length >= 2:
                    Log.LogMessage(MessageImportance.Normal, "installo: " + Unescape(parts[1]));
                    break;
                case "D" when parts.Length >= 7:
                    LogDiagnostic(parts);
                    break;
                case "R" when parts.Length >= 3:
                    var value = Unescape(parts[2]);
                    switch (parts[1])
                    {
                        case "msi":
                            MsiPath = value;
                            break;
                        case "bundle":
                            BundlePath = value;
                            files.Insert(0, new TaskItem(value));
                            break;
                        case "file":
                            files.Add(new TaskItem(value));
                            break;
                        case "ok":
                            succeeded = value == "true";
                            break;
                    }

                    break;
                default:
                    Log.LogMessage(MessageImportance.Low, line);
                    break;
            }
        }

        private void LogDiagnostic(string[] parts)
        {
            var severity = parts[1];
            var code = parts[2];
            var file = Unescape(parts[3]);
            int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var line);
            int.TryParse(parts[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out var column);
            var message = Unescape(parts[6]);
            var path = file.Length == 0 ? null : file;

            var asError = severity == "error" || (severity == "warning" && IsErrorWarning(code));
            if (asError)
                Log.LogError(null, code, null, path, line, column, 0, 0, message);
            else if (severity == "warning")
                Log.LogWarning(null, code, null, path, line, column, 0, 0, message);
            else
                Log.LogMessage(null, code, null, path, line, column, 0, 0, MessageImportance.Normal, message);
        }

        private bool IsErrorWarning(string code)
        {
            if (TreatWarningsAsErrors)
                return true;
            if (string.IsNullOrWhiteSpace(WarningsAsErrors))
                return false;
            foreach (var item in WarningsAsErrors!.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (string.Equals(item.Trim(), code, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static string Unescape(string text)
        {
            if (text.IndexOf('\\') < 0)
                return text;
            var sb = new StringBuilder(text.Length);
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] == '\\' && i + 1 < text.Length)
                {
                    i++;
                    sb.Append(text[i] switch { 't' => '\t', 'n' => '\n', 'r' => '\r', _ => text[i] });
                }
                else
                {
                    sb.Append(text[i]);
                }
            }

            return sb.ToString();
        }
    }
}
