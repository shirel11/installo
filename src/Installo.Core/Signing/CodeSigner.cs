using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Installo.Core.Diagnostics;

namespace Installo.Core.Signing;

/// <summary>
/// Signs files with signtool.exe (or an external command). Signing failures are returned as diagnostics
/// (INS5001 and up) instead of exceptions. The PFX password is never logged: echoed command lines are redacted.
/// <list type="bullet">
/// <item>INS5001 signtool not found.</item>
/// <item>INS5002 invalid or incomplete signing options.</item>
/// <item>INS5003 signing failed.</item>
/// <item>INS5004 timestamp server failed after all retries.</item>
/// <item>INS5005 file to sign not found.</item>
/// </list>
/// </summary>
public sealed class CodeSigner
{
    private const int MaxAttempts = 3;
    private const int MaxCommandLineChars = 6000;

    private readonly Action<string>? _commandLog;
    private readonly string? _signToolPath;
    private readonly TimeSpan _retryDelay;

    /// <summary>Creates a signer.</summary>
    /// <param name="commandLog">Receives each command line before it runs, with secrets redacted.</param>
    /// <param name="signToolPath">Explicit signtool.exe path; when null <see cref="SignToolLocator"/> is used.</param>
    /// <param name="retryDelay">Base delay for timestamp retries (doubles each attempt). Default 2 seconds.</param>
    public CodeSigner(Action<string>? commandLog = null, string? signToolPath = null, TimeSpan? retryDelay = null)
    {
        _commandLog = commandLog;
        _signToolPath = signToolPath;
        _retryDelay = retryDelay ?? TimeSpan.FromSeconds(2);
    }

    /// <summary>Signs every file. Returns an empty list on success.</summary>
    public IReadOnlyList<Diagnostic> Sign(IEnumerable<string> files, SigningOptions options)
    {
        var diagnostics = new List<Diagnostic>();
        List<string> list = files.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (options.Provider == SigningProvider.None || list.Count == 0)
        {
            return diagnostics;
        }

        foreach (string missing in list.Where(f => !File.Exists(f)).ToList())
        {
            diagnostics.Add(new Diagnostic(SigningCodes.FileNotFound, Severity.Error, $"File to sign was not found: '{missing}'."));
            list.Remove(missing);
        }

        string? optionError = Validate(options);
        if (optionError is not null)
        {
            diagnostics.Add(new Diagnostic(SigningCodes.InvalidOptions, Severity.Error, optionError));
            return diagnostics;
        }

        string? tempMetadata = null;
        try
        {
            if (options.Provider == SigningProvider.Command)
            {
                foreach (string file in list)
                {
                    RunCommandTemplate(file, options, diagnostics);
                }

                return diagnostics;
            }

            string? signTool = _signToolPath ?? SignToolLocator.Find();
            if (signTool is null)
            {
                diagnostics.Add(new Diagnostic(SigningCodes.SignToolNotFound, Severity.Error,
                    $"signtool.exe was not found. Install the Windows SDK or set {SignToolLocator.EnvironmentVariable} to its full path."));
                return diagnostics;
            }

            var common = new List<string>();
            string? secret = null;
            if (options.Provider == SigningProvider.PfxFile)
            {
                secret = Environment.GetEnvironmentVariable(options.PfxPasswordEnvVar!);
            }

            if (options.Provider == SigningProvider.AzureArtifactSigning)
            {
                string? dlib = options.DlibPath ?? LocateDlib();
                if (dlib is null || !File.Exists(dlib))
                {
                    diagnostics.Add(new Diagnostic(SigningCodes.InvalidOptions, Severity.Error,
                        $"The Artifact Signing dlib was not found. Set {SigningOptions.DlibEnvironmentVariable} or SigningOptions.DlibPath."));
                    return diagnostics;
                }

                tempMetadata = Path.Combine(Path.GetTempPath(), "installo-sign-" + Guid.NewGuid().ToString("N") + ".json");
                File.WriteAllText(tempMetadata, JsonSerializer.Serialize(new Dictionary<string, string>
                {
                    ["Endpoint"] = options.Endpoint!,
                    ["CodeSigningAccountName"] = options.Account!,
                    ["CertificateProfileName"] = options.CertificateProfile!,
                }), new UTF8Encoding(false));
                common.AddRange(BuildBase(options));
                common.AddRange(["/dlib", dlib, "/dmdf", tempMetadata]);
            }
            else
            {
                common.AddRange(BuildBase(options));
                if (options.Provider == SigningProvider.CertificateStore)
                {
                    common.AddRange(["/sha1", options.Thumbprint!]);
                    if (options.MachineStore)
                    {
                        common.Add("/sm");
                    }
                }
                else
                {
                    common.AddRange(["/f", options.PfxPath!, "/p", secret!]);
                }
            }

            foreach (List<string> batch in Batch(list, common))
            {
                RunSignTool(signTool, common, batch, secret, diagnostics);
            }
        }
        finally
        {
            if (tempMetadata is not null)
            {
                try { File.Delete(tempMetadata); } catch (IOException) { }
            }
        }

        return diagnostics;
    }

    private static IEnumerable<string> BuildBase(SigningOptions o)
    {
        yield return "sign";
        yield return "/fd";
        yield return "SHA256";
        if (o.EffectiveTimestampUrl is { } ts)
        {
            yield return "/tr";
            yield return ts;
            yield return "/td";
            yield return "SHA256";
        }

        if (!string.IsNullOrEmpty(o.Description))
        {
            yield return "/d";
            yield return o.Description;
        }

        if (!string.IsNullOrEmpty(o.DescriptionUrl))
        {
            yield return "/du";
            yield return o.DescriptionUrl;
        }
    }

    private static string? Validate(SigningOptions o) => o.Provider switch
    {
        SigningProvider.CertificateStore when string.IsNullOrWhiteSpace(o.Thumbprint) => "CertificateStore signing needs a Thumbprint.",
        SigningProvider.PfxFile when string.IsNullOrWhiteSpace(o.PfxPath) => "PfxFile signing needs PfxPath.",
        SigningProvider.PfxFile when string.IsNullOrWhiteSpace(o.PfxPasswordEnvVar) => "PfxFile signing needs PfxPasswordEnvVar (the name of an environment variable; never put the password in the project).",
        SigningProvider.PfxFile when Environment.GetEnvironmentVariable(o.PfxPasswordEnvVar!) is null => $"Environment variable '{o.PfxPasswordEnvVar}' with the PFX password is not set.",
        SigningProvider.AzureArtifactSigning when string.IsNullOrWhiteSpace(o.Endpoint) || string.IsNullOrWhiteSpace(o.Account) || string.IsNullOrWhiteSpace(o.CertificateProfile) => "AzureArtifactSigning needs Endpoint, Account and CertificateProfile.",
        SigningProvider.Command when string.IsNullOrWhiteSpace(o.CommandTemplate) || !o.CommandTemplate.Contains("{file}", StringComparison.Ordinal) => "Command signing needs a CommandTemplate containing the {file} placeholder.",
        _ => null,
    };

    private static string? LocateDlib()
    {
        string? fromEnv = Environment.GetEnvironmentVariable(SigningOptions.DlibEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return fromEnv;
        }

        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] roots =
        [
            Path.Combine(local, "Microsoft", "MicrosoftArtifactSigningClientTools"),
            Path.Combine(local, "Microsoft", "MicrosoftTrustedSigningClientTools"),
            AppContext.BaseDirectory,
        ];
        string[] names = ["Azure.CodeSigning.Dlib.dll", "Microsoft.ArtifactSigning.Dlib.dll"];
        foreach (string root in roots.Where(Directory.Exists))
        {
            foreach (string name in names)
            {
                string candidate = Path.Combine(root, name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static IEnumerable<List<string>> Batch(List<string> files, List<string> common)
    {
        int baseLen = common.Sum(a => a.Length + 3);
        var batch = new List<string>();
        int len = baseLen;
        foreach (string f in files)
        {
            if (batch.Count > 0 && len + f.Length + 3 > MaxCommandLineChars)
            {
                yield return batch;
                batch = [];
                len = baseLen;
            }

            batch.Add(f);
            len += f.Length + 3;
        }

        if (batch.Count > 0)
        {
            yield return batch;
        }
    }

    private void RunSignTool(string signTool, List<string> common, List<string> batch, string? secret, List<Diagnostic> diagnostics)
    {
        var args = new List<string>(common);
        args.AddRange(batch);
        string echo = Redact(signTool, args, secret);
        string target = batch.Count == 1 ? $"'{batch[0]}'" : $"{batch.Count} files";

        for (int attempt = 1; ; attempt++)
        {
            _commandLog?.Invoke(echo);
            (int exit, string output) = Run(signTool, args);
            if (exit == 0)
            {
                return;
            }

            output = secret is { Length: > 0 } ? output.Replace(secret, "***", StringComparison.Ordinal) : output;
            bool timestampProblem = output.Contains("timestamp", StringComparison.OrdinalIgnoreCase);
            if (timestampProblem && attempt < MaxAttempts)
            {
                Thread.Sleep(_retryDelay * Math.Pow(2, attempt - 1));
                continue;
            }

            string code = timestampProblem ? SigningCodes.TimestampFailed : SigningCodes.SigningFailed;
            string what = timestampProblem ? $"Timestamping failed after {MaxAttempts} attempts" : "Signing failed";
            diagnostics.Add(new Diagnostic(code, Severity.Error, $"{what} for {target} (signtool exit {exit}): {output.Trim()}"));
            return;
        }
    }

    private void RunCommandTemplate(string file, SigningOptions options, List<Diagnostic> diagnostics)
    {
        string line = options.CommandTemplate!.Replace("{file}", "\"" + file + "\"", StringComparison.Ordinal);
        string exe;
        string rest;
        if (line.StartsWith('"'))
        {
            int end = line.IndexOf('"', 1);
            exe = end < 0 ? line.Trim('"') : line[1..end];
            rest = end < 0 ? "" : line[(end + 1)..];
        }
        else
        {
            int space = line.IndexOf(' ');
            exe = space < 0 ? line : line[..space];
            rest = space < 0 ? "" : line[(space + 1)..];
        }

        _commandLog?.Invoke(line);
        (int exit, string output) = Run(exe, null, rest.Trim());
        if (exit != 0)
        {
            diagnostics.Add(new Diagnostic(SigningCodes.SigningFailed, Severity.Error, $"Signing command failed for '{file}' (exit {exit}): {output.Trim()}"));
        }
    }

    private static string Redact(string exe, List<string> args, string? secret)
    {
        var sb = new StringBuilder(Quote(exe));
        for (int i = 0; i < args.Count; i++)
        {
            string a = args[i];
            bool isPassword = i > 0 && args[i - 1].Equals("/p", StringComparison.OrdinalIgnoreCase);
            if (isPassword || (secret is { Length: > 0 } && a.Contains(secret, StringComparison.Ordinal)))
            {
                a = "***";
            }

            sb.Append(' ').Append(Quote(a));
        }

        return sb.ToString();
    }

    private static string Quote(string s) => s.Contains(' ') ? "\"" + s + "\"" : s;

    private static (int Exit, string Output) Run(string exe, List<string>? args, string? rawArguments = null)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (args is not null)
        {
            foreach (string a in args)
            {
                psi.ArgumentList.Add(a);
            }
        }
        else if (!string.IsNullOrEmpty(rawArguments))
        {
            psi.Arguments = rawArguments;
        }

        try
        {
            using Process p = Process.Start(psi)!;
            Task<string> err = p.StandardError.ReadToEndAsync();
            string stdout = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return (p.ExitCode, stdout + err.Result);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return (-1, $"Could not start '{exe}': {ex.Message}");
        }
    }
}
