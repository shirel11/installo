using System.Text;
using System.Text.RegularExpressions;
using Installo.Core.Diagnostics;

namespace Installo.Core.Analysis;

/// <summary>Parses a verbose Windows Installer log (<c>msiexec /l*v</c>) into a <see cref="MsiLogAnalysis"/>.</summary>
public static partial class MsiLogAnalyzer
{
    private const string Mask = "********";

    /// <summary>Pseudo message number of <see cref="LogError"/> for a failed launch condition or a refused downgrade (not a real installer number).</summary>
    public const int LaunchConditionCode = 0;

    /// <summary>Reads and analyzes a log file. UTF-16 (with or without BOM), UTF-8 and ANSI are supported.</summary>
    /// <param name="logPath">Path of the log file.</param>
    public static MsiLogAnalysis Analyze(string logPath)
    {
        var text = DecodeFile(logPath);
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        return Analyze(logPath, lines);
    }

    /// <summary>Decodes a log file by BOM, then by a UTF-16 heuristic, then UTF-8, then ANSI.</summary>
    internal static string DecodeFile(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 4 && bytes[1] == 0 && bytes[3] == 0 && bytes[0] != 0)
            return Encoding.Unicode.GetString(bytes);
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    private static MsiLogAnalysis Analyze(string path, string[] lines)
    {
        string? product = null, version = null;
        int? exitCode = null;
        bool? productSucceeded = null;
        var starts = new Dictionary<string, (int Line, TimeSpan Time)>(StringComparer.OrdinalIgnoreCase);
        var actions = new List<LogAction>();
        var errors = new List<LogError>();
        var messageLines = new HashSet<int>(); // lines of real "Error N." messages, preferred over internal notes
        var props = new Dictionary<string, (string Scope, string Value)>(StringComparer.OrdinalIgnoreCase);
        var filesInUse = new List<FileInUse>();
        var restart = new List<string>();
        var clientLines = 0;
        var serverLines = 0;
        int? clientReturn = null, serverReturn = null;
        var reboot = false;
        var failureIdx = -1;
        string? failingAction = null, caName = null, caLocation = null;
        var mutexBusy = false;
        string? currentAction = null, blockMessage = null;
        var actionMessages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.StartsWith("MSI (c)", StringComparison.Ordinal))
                clientLines++;
            else if (line.StartsWith("MSI (s)", StringComparison.Ordinal))
                serverLines++;

            if (MainEngine().Match(line) is { Success: true } me)
            {
                var value = int.Parse(me.Groups["v"].Value);
                if (me.Groups["side"].Value == "c")
                    clientReturn = value;
                else
                    serverReturn = value;
                if (value is 3010 or 1641)
                    reboot = true;
            }

            if (ProductResult().Match(line) is { Success: true } pr)
            {
                product ??= pr.Groups["p"].Value;
                productSucceeded = pr.Groups["r"].Value.StartsWith("completed", StringComparison.Ordinal);
            }

            if (ProductInfo().Match(line) is { Success: true } pi)
            {
                product = pi.Groups["n"].Value;
                version = pi.Groups["v"].Value;
                exitCode = int.Parse(pi.Groups["s"].Value);
            }

            if (ActionStart().Match(line) is { Success: true } a)
            {
                starts[a.Groups["n"].Value] = (i + 1, ParseTime(a.Groups["t"].Value));
                currentAction = a.Groups["n"].Value;
            }
            else if (currentAction is not null && ProductMessage().Match(line) is { Success: true } pm
                && !ProductResult().IsMatch(line) && !actionMessages.ContainsKey(currentAction))
            {
                // "Product: <name> -- <text>" inside an action is the message that action showed the user,
                // for example the text of a failed launch condition.
                actionMessages[currentAction] = pm.Groups["m"].Value.Trim();
            }
            else if (ActionEnd().Match(line) is { Success: true } e)
            {
                var name = e.Groups["n"].Value;
                var ret = int.Parse(e.Groups["r"].Value);
                var startLine = 0;
                var elapsed = TimeSpan.Zero;
                if (starts.Remove(name, out var s))
                {
                    startLine = s.Line;
                    elapsed = ParseTime(e.Groups["t"].Value) - s.Time;
                    if (elapsed < TimeSpan.Zero)
                        elapsed += TimeSpan.FromDays(1);
                }

                actions.Add(new LogAction(name, elapsed, ret, startLine));
                if (ret == 3 && failureIdx < 0)
                {
                    failureIdx = i;
                    failingAction = name;
                }

                if (ret == 3 && blockMessage is null && actionMessages.TryGetValue(name, out var shown)
                    && (name.Equals("LaunchConditions", StringComparison.OrdinalIgnoreCase) || DowngradeText().IsMatch(shown)))
                    blockMessage = shown;
            }

            if (Error().Match(line) is { Success: true } er)
            {
                var code = int.Parse(er.Groups["c"].Value);
                AddError(errors, code, er.Groups["m"].Value, i + 1);
                messageLines.Add(i + 1);
                if (code is 1721 or 1722 or 1723 && CustomActionDetail().Match(line) is { Success: true } d)
                {
                    caName ??= d.Groups["a"].Value;
                    caLocation ??= d.Groups["l"].Value.Trim();
                }
            }
            else if (Note().Match(line) is { Success: true } no)
            {
                var code = int.Parse(no.Groups["c"].Value);
                if (!MsiErrorCatalog.IsNoise(code) && code >= 1000)
                {
                    AddError(errors, code, no.Groups["m"].Value.Trim(), i + 1);
                    if (code is 1721 or 1722 or 1723)
                        caName ??= NoteField2().Match(no.Groups["m"].Value) is { Success: true } f ? f.Groups[1].Value : null;
                }
            }

            if (CaReturned().Match(line) is { Success: true } cr)
                caName ??= cr.Groups["a"].Value;

            if (InUse().Match(line) is { Success: true } iu)
                filesInUse.Add(new FileInUse(iu.Groups["f"].Value, iu.Groups["p"].Value, int.Parse(iu.Groups["i"].Value)));
            else if (InUse1306().Match(line) is { Success: true } iu2)
                filesInUse.Add(new FileInUse(iu2.Groups["f"].Value, null, null));

            if (line.Contains("estart Manager", StringComparison.OrdinalIgnoreCase) || line.Contains("RESTART MANAGER", StringComparison.Ordinal))
            {
                if (restart.Count < 20)
                    restart.Add(line.Trim());
            }

            if (RebootHint().IsMatch(line) && !line.Contains("Skipping action", StringComparison.OrdinalIgnoreCase))
                reboot = true;

            if (line.Contains("Failed to grab execution mutex", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Another installation is in progress", StringComparison.OrdinalIgnoreCase))
                mutexBusy = true;

            if (PropertyLine().Match(line) is { Success: true } pl)
                props[pl.Groups["s"].Value + ":" + pl.Groups["n"].Value] = (pl.Groups["s"].Value, pl.Groups["v"].Value);
        }

        // Redaction: name patterns plus MsiHiddenProperties.
        var hidden = props.Where(p => p.Key.EndsWith(":MsiHiddenProperties", StringComparison.OrdinalIgnoreCase))
            .SelectMany(p => p.Value.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var redactor = new Redactor(hidden);

        var properties = props
            .Select(p =>
            {
                var name = p.Key[(p.Key.IndexOf(':') + 1)..];
                var secret = redactor.IsSecretName(name);
                return new LogProperty(p.Value.Scope, name, secret ? Mask : p.Value.Value, secret);
            })
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Scope, StringComparer.Ordinal)
            .ToList();

        var redactedErrors = errors.Select(e => e with { Message = redactor.Redact(e.Message) }).ToList();

        // Exit code and outcome.
        exitCode ??= serverReturn ?? clientReturn;
        if (exitCode is null && mutexBusy)
            exitCode = 1618;
        var outcome = LogOutcome.Unknown;
        if (exitCode is 0)
            outcome = LogOutcome.Succeeded;
        else if (exitCode is 3010 or 1641)
            outcome = LogOutcome.SucceededRebootRequired;
        else if (exitCode is not null || productSucceeded == false || failureIdx >= 0)
            outcome = LogOutcome.Failed;
        else if (productSucceeded == true)
            outcome = reboot ? LogOutcome.SucceededRebootRequired : LogOutcome.Succeeded;
        if (outcome == LogOutcome.Succeeded && reboot)
            outcome = LogOutcome.SucceededRebootRequired;

        // Primary error: the closest real error at or before the failure, else the first error, else the last one.
        // A failed launch condition or a refused downgrade is the real cause and wins over any note.
        // Known harmless notes (see MsiErrorCatalog.IsBenign) rank below every real error and are never the
        // primary error, so a blocked install is not blamed on "inprogressinstallinfo.ipi".
        LogError? primary = null;
        ErrorExplanation? blockExplanation = null;
        if (outcome == LogOutcome.Failed)
        {
            if (blockMessage is not null)
            {
                var message = redactor.Redact(blockMessage);
                primary = new LogError(LaunchConditionCode, message, failureIdx + 1);
                blockExplanation = DowngradeText().IsMatch(blockMessage)
                    ? new ErrorExplanation(LaunchConditionCode, "Downgrade refused",
                        $"The package refused to install because a newer version is already on the machine: \"{message}\".",
                        "Uninstall the newer version first, or install a package with a higher version number.")
                    : new ErrorExplanation(LaunchConditionCode, "Blocked by a launch condition",
                        $"The package checked a requirement before installing and it was not met: \"{message}\".",
                        "Fix what the message says (the machine does not meet a requirement of the package), or change the requirement in the project, then install again.");
            }
            else
            {
                var real = redactedErrors.Where(e => !MsiErrorCatalog.IsBenign(e.Code, e.Message)).ToList();
                if (failureIdx >= 0)
                {
                    var window = real.Where(e => e.Line <= failureIdx + 1 && e.Line >= failureIdx + 1 - 60).ToList();
                    primary = window.LastOrDefault(e => messageLines.Contains(e.Line)) ?? window.LastOrDefault();
                }

                primary ??= real.FirstOrDefault();
                if (primary is null && mutexBusy)
                    primary = new LogError(1618, "Another installation is in progress.", 0);
            }
        }

        // Benign notes stay in the list but come after the real errors.
        redactedErrors = [.. redactedErrors.Where(e => !MsiErrorCatalog.IsBenign(e.Code, e.Message)),
            .. redactedErrors.Where(e => MsiErrorCatalog.IsBenign(e.Code, e.Message))];

        var exitExplanation = exitCode is { } ec ? MsiErrorCatalog.ForExitCode(ec) : null;
        var explanation = blockExplanation ?? (primary is { } p0 ? MsiErrorCatalog.ForMessage(p0.Code) : null);
        if (explanation is null && outcome == LogOutcome.Failed)
            explanation = exitExplanation;
        var exitExtra = exitExplanation is not null && !ReferenceEquals(exitExplanation, explanation) && outcome == LogOutcome.Failed
            ? exitExplanation
            : null;

        // Tail before the failure.
        var tailEnd = failureIdx >= 0
            ? failureIdx
            : primary is { Line: > 0 } p1 ? p1.Line - 1 : lines.Length;
        tailEnd = Math.Min(tailEnd, lines.Length);
        var tail = outcome == LogOutcome.Failed
            ? lines.Take(tailEnd + (failureIdx >= 0 ? 1 : 0)).Where(l => l.Length > 0).TakeLast(30).Select(redactor.Redact).ToList()
            : [];

        var slowest = actions
            .Where(a => a.Elapsed > TimeSpan.Zero)
            .OrderByDescending(a => a.Elapsed)
            .Take(10)
            .ToList();

        var phases = new List<LogPhase>();
        if (clientLines > 0)
            phases.Add(new LogPhase("Client", clientLines, clientReturn));
        if (serverLines > 0)
            phases.Add(new LogPhase("Server", serverLines, serverReturn));

        var analysis = new MsiLogAnalysis
        {
            LogPath = path,
            Product = product,
            ProductVersion = version,
            Outcome = outcome,
            ExitCode = exitCode,
            Phases = phases,
            FailingAction = failingAction,
            FailingCustomAction = caName,
            FailingCustomActionLocation = caLocation,
            FailureLine = failureIdx >= 0 ? failureIdx + 1 : 0,
            PrimaryError = primary,
            Errors = redactedErrors.Take(20).ToList(),
            Explanation = explanation,
            ExitCodeExplanation = exitExtra,
            FilesInUse = filesInUse.DistinctBy(f => (f.File, f.ProcessId)).ToList(),
            RestartManager = restart.Select(redactor.Redact).ToList(),
            RebootRequired = reboot,
            SlowestActions = slowest,
            Properties = properties,
            LinesBeforeFailure = tail,
        };
        return analysis with { Diagnostics = BuildDiagnostics(analysis, path) };
    }

    private static List<Diagnostic> BuildDiagnostics(MsiLogAnalysis a, string path)
    {
        var d = new List<Diagnostic>();
        var loc = new SourceLocation(path, Math.Max(a.FailureLine, 1), 1);
        switch (a.Outcome)
        {
            case LogOutcome.Failed:
                var what = a.Explanation?.Title ?? "installation failed";
                var where = a.FailingAction is null ? "" : $" in action {a.FailingAction}";
                d.Add(new Diagnostic(AnalysisCodes.LogOperationFailed, Severity.Error, $"{what}{where} (exit code {a.ExitCode?.ToString() ?? "unknown"}). {a.Explanation?.Fix}".Trim(), loc));
                break;
            case LogOutcome.Unknown:
                d.Add(new Diagnostic(AnalysisCodes.LogNoResult, Severity.Warning, "The log does not show a result. It may be truncated or not a verbose log (use msiexec /l*v).", new SourceLocation(path, 1, 1)));
                break;
        }

        if (a.RebootRequired)
            d.Add(new Diagnostic(AnalysisCodes.LogRestartRequired, Severity.Warning, "A restart is required to finish the operation (exit code 3010 is not a failure).", new SourceLocation(path, 1, 1)));
        if (a.FilesInUse.Count > 0)
            d.Add(new Diagnostic(AnalysisCodes.LogFilesInUse, Severity.Warning, $"{a.FilesInUse.Count} file(s) were in use: {string.Join(", ", a.FilesInUse.Take(3).Select(f => f.File))}. Close the application or allow Restart Manager to restart it.", new SourceLocation(path, 1, 1)));
        return d;
    }

    private static void AddError(List<LogError> errors, int code, string message, int line)
    {
        if (MsiErrorCatalog.IsNoise(code))
            return;
        if (errors.Any(e => e.Code == code && e.Line == line))
            return;
        errors.Add(new LogError(code, message.Trim(), line));
    }

    private static TimeSpan ParseTime(string t) =>
        TimeSpan.TryParse(t, System.Globalization.CultureInfo.InvariantCulture, out var ts) ? ts : TimeSpan.Zero;

    [GeneratedRegex(@"^MSI \((?<side>[cs])\).*?MainEngineThread is returning (?<v>-?\d+)")]
    private static partial Regex MainEngine();

    [GeneratedRegex(@"Product: (?<p>.+?) -- (?:Installation|Removal|Configuration)(?: operation)? (?<r>completed successfully|failed)")]
    private static partial Regex ProductResult();

    [GeneratedRegex(@"Product: (?<p>.+?) -- (?<m>.+)$")]
    private static partial Regex ProductMessage();

    [GeneratedRegex(@"newer version|downgrade|later version", RegexOptions.IgnoreCase)]
    private static partial Regex DowngradeText();

    [GeneratedRegex(@"Product Name: (?<n>.+?)\. Product Version: (?<v>.+?)\. Product Language: \d+\. Manufacturer: .*?Installation success or error status: (?<s>\d+)")]
    private static partial Regex ProductInfo();

    [GeneratedRegex(@"^Action start (?<t>\d{1,2}:\d{2}:\d{2}): (?<n>[^\s.]+(?:\.[^\s.]+)*)\.?\s*$")]
    private static partial Regex ActionStart();

    [GeneratedRegex(@"^Action ended (?<t>\d{1,2}:\d{2}:\d{2}): (?<n>.+?)\. Return value (?<r>\d+)\.")]
    private static partial Regex ActionEnd();

    [GeneratedRegex(@"\bError (?<c>\d{4,5})\.\s*(?<m>.*)$")]
    private static partial Regex Error();

    [GeneratedRegex(@"Note: 1: (?<c>\d{4}) (?<m>.*)$")]
    private static partial Regex Note();

    [GeneratedRegex(@"2: (\S+)")]
    private static partial Regex NoteField2();

    [GeneratedRegex(@"Action (?<a>[^,\s]+), (?:location|library): (?<l>[^,]*)")]
    private static partial Regex CustomActionDetail();

    [GeneratedRegex(@"CustomAction (?<a>\S+) returned actual error code (?<c>\d+)")]
    private static partial Regex CaReturned();

    [GeneratedRegex(@"The file (?<f>.+?) is being held in use by the following process: Name: (?<p>.+?), Id: (?<i>\d+)")]
    private static partial Regex InUse();

    [GeneratedRegex(@"Error 1306\. The file '(?<f>.+?)' is in use")]
    private static partial Regex InUse1306();

    [GeneratedRegex(@"requires a system restart|ScheduleReboot\b|ForceReboot\b|reboot (is )?required|RebootRequired", RegexOptions.IgnoreCase)]
    private static partial Regex RebootHint();

    [GeneratedRegex(@"^Property\((?<s>[SC])\): (?<n>\S+) = (?<v>.*)$")]
    private static partial Regex PropertyLine();

    /// <summary>Hides secret values by property name and inside free text.</summary>
    private sealed partial class Redactor
    {
        private readonly HashSet<string> _hidden;
        private readonly Regex _inline;

        public Redactor(HashSet<string> hidden)
        {
            _hidden = hidden;
            var names = string.Join("|", new[] { @"[A-Za-z0-9_]*(?:PASSWORD|PWD|SECRET|TOKEN)[A-Za-z0-9_]*" }
                .Concat(hidden.Select(Regex.Escape)));
            _inline = new Regex($@"(?<![A-Za-z0-9_])(?<n>{names})(?<sep>\s*=\s*)(?:""[^""]*""|\S+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        }

        public bool IsSecretName(string name) =>
            _hidden.Contains(name) || SecretName().IsMatch(name);

        public string Redact(string text) => _inline.Replace(text, m => $"{m.Groups["n"].Value}{m.Groups["sep"].Value}{Mask}");

        [GeneratedRegex("PASSWORD|PWD|SECRET|TOKEN", RegexOptions.IgnoreCase)]
        private static partial Regex SecretName();
    }
}
