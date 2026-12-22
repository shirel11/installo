using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using Installo.Core.Build.CustomActions;
using Installo.Core.Build.Ui;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>
/// Checks (validations) and steps (operations during the install). See <c>docs/steps.md</c>.
/// </summary>
/// <remarks>
/// Checks run in the modern UI when the user presses Next (the <c>checks</c> of <c>pages.json</c>) and again when the install starts: the
/// immediate action <c>Installo_Checks</c> reads the <c>InstalloCheck</c> table. Steps are rows of <c>InstalloStep</c>; one scheduler, rollback and
/// deferred action per stage (before the files, after the files, end) evaluate the phase (first install, upgrade, repair, removal) and the condition
/// of each row at run time and pass the formatted values through CustomActionData.
/// </remarks>
internal sealed partial class PackagePlanner
{
    private const int MaxCheckScriptBytes = 64 * 1024;
    private const int MaxChecks = 200;
    private const int MaxSteps = 200;

    // The folder check of the steps that run an installed file as LocalSystem: before the old version is removed (1410) and before anything is copied.
    private const int StepCheckSequence = 1408;
    private const string StepCheckAction = "InstalloStepCheck";
    private const string StepCheckProperty = "InstalloStepCheckFirst"; // kCheckFirst in steps.cpp

    private static readonly string[] RefusedRootProperties =
    [
        "ProgramFilesFolder", "ProgramFiles64Folder", "CommonFilesFolder", "CommonFiles64Folder", "WindowsFolder", "SystemFolder", "System64Folder",
        "WindowsVolume", "ProfileFolder", "PersonalFolder", "AppDataFolder", "LocalAppDataFolder", "DesktopFolder", "TempFolder",
        "ProgramMenuFolder", "StartMenuFolder", "StartupFolder", "FontsFolder", "CommonAppDataFolder",
    ];

    /// <summary>The distinct script files of the checks, in resource order: the file at index <c>i</c> is the resource <c>chk{i}.ps1</c> of the modern UI.</summary>
    internal static IReadOnlyList<string> CheckScriptPaths(IReadOnlyList<PageSpec> pages, UiSpec? ui, IReadOnlyList<CheckSpec> topLevel, string projectDirectory)
    {
        var paths = new List<string>();
        foreach (var check in AllChecks(pages, ui, topLevel).Where(c => c.Script is not null))
        {
            var full = UiBlocks.ResolvePath(projectDirectory, check.Script!);
            if (!paths.Contains(full, StringComparer.OrdinalIgnoreCase))
            {
                paths.Add(full);
            }
        }

        return paths;
    }

    /// <summary>Resource name of the script at <paramref name="index"/>.</summary>
    internal static string CheckScriptName(int index) => "chk" + index.ToString(CultureInfo.InvariantCulture) + ".ps1";

    /// <summary>Every check: of the fields of the pages (blocks included), of the fields of the standard screens, then the top-level ones.</summary>
    internal static IEnumerable<CheckSpec> AllChecks(IReadOnlyList<PageSpec> pages, UiSpec? ui, IReadOnlyList<CheckSpec> topLevel) =>
        pages.SelectMany(p => p.Fields).Concat(UiBlocks.ScreenFields(ui)).SelectMany(f => f.Checks).Concat(topLevel);

    /// <summary>True when any check exists (<c>pages.json</c> is then at least version 4).</summary>
    internal static bool ChecksUsed(IReadOnlyList<PageSpec> pages, UiSpec? ui, IReadOnlyList<CheckSpec>? topLevel) =>
        AllChecks(pages, ui, topLevel ?? []).Any();

    [ThreadStatic]
    private static IReadOnlyList<string>? _checkScripts;

    private static void WriteChecks(Utf8JsonWriter json, IReadOnlyList<CheckSpec> checks, bool topLevel)
    {
        json.WriteStartArray("checks");
        foreach (var check in checks)
        {
            json.WriteStartObject();
            json.WriteString("kind", CheckSpec.KeyOf(check.Kind));
            json.WriteString("message", check.Message);
            if (check.Id is not null)
            {
                json.WriteString("id", check.Id);
            }

            WriteIfSet(json, "when", check.When);
            if (check.Severity == CheckSeverity.Warning)
            {
                json.WriteString("severity", "warning");
            }

            if (topLevel)
            {
                WriteIfSet(json, "value", check.Value);
                json.WriteString("on", (check.On ?? "ready").ToLowerInvariant());
            }

            if (!check.Expect)
            {
                json.WriteBoolean("expect", false);
            }

            if (check.Paths.Count > 0)
            {
                json.WriteStartArray("paths");
                foreach (var path in check.Paths)
                {
                    json.WriteStringValue(path);
                }

                json.WriteEndArray();
            }

            if (check.Kind == CheckKind.FreeSpaceMb)
            {
                json.WriteNumber("number", check.Number);
            }

            WriteIfSet(json, "text", check.Text);
            if (check.Script is not null)
            {
                // the index of the script among the distinct script files, as the build embeds them (chk0.ps1, chk1.ps1, ...)
                var scripts = _checkScripts ?? [];
                var index = scripts.ToList().FindIndex(s => string.Equals(s, check.Script, StringComparison.OrdinalIgnoreCase));
                json.WriteString("script", index >= 0 ? CheckScriptName(index) : check.Script);
                WriteIfSet(json, "arguments", check.Arguments);
            }

            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    private static string FlowName(ScreenFlow flow) => flow switch { ScreenFlow.Install => "install", ScreenFlow.Upgrade => "upgrade", _ => "both" };

    private static string And(params string?[] parts)
    {
        var present = parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()).ToList();
        return present.Count switch { 0 => "", 1 => present[0], _ => string.Join(" AND ", present.Select(p => "(" + p + ")")) };
    }

    private static string StepPath(string text) => IsRelativeStepPath(text) ? "[INSTALLDIR]" + text.Replace('/', '\\') : text;

    private static bool IsRelativeStepPath(string text) =>
        text.Length > 0 && !text.StartsWith('[') && !text.StartsWith('\\') && !text.StartsWith('/') && !(text.Length >= 2 && text[1] == ':') && !text.StartsWith('%');

    /// <summary>Rows for the install-start checks. Reports problems and skips the check concerned.</summary>
    private List<CheckRowSpec> BuildChecks()
    {
        var rows = new List<CheckRowSpec>();
        var scripts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ui = _project.Ui ?? UiSpec.Default;
        var position = 0;

        void Add(CheckSpec check, string value, ScreenFlow flow, string? conditionOwner, string? extraCondition, object at)
        {
            if (++position > MaxChecks)
            {
                if (position == MaxChecks + 1)
                {
                    Report(Severity.Error, CheckCodes.TooMany, $"Too many checks: at most {MaxChecks} are supported.", at);
                }

                return;
            }

            string? binary = null;
            FileInfo? scriptFile = null;
            if (check.Script is not null)
            {
                var full = UiBlocks.ResolvePath(_project.ProjectDirectory, check.Script);
                if (!File.Exists(full))
                {
                    Report(Severity.Error, CheckCodes.ScriptFile, Directory.Exists(full)
                        ? $"The check script '{full}' is a folder. Point the asset at a .ps1 file."
                        : $"The check script '{full}' was not found. Paths of assets are relative to the YAML file.", at);
                    return;
                }

                scriptFile = new FileInfo(full);
                if (scriptFile.Length > MaxCheckScriptBytes)
                {
                    Report(Severity.Error, CheckCodes.ScriptFile, $"The check script '{scriptFile.Name}' is {scriptFile.Length / 1024} KB; a check script can be at most {MaxCheckScriptBytes / 1024} KB because it is carried in the installer.", at);
                    return;
                }

                if (!scripts.TryGetValue(full, out binary))
                {
                    binary = "InstalloCheckScript" + (scripts.Count + 1).ToString(CultureInfo.InvariantCulture);
                    scripts[full] = binary;
                }
            }

            rows.Add(new CheckRowSpec("Chk" + position.ToString(CultureInfo.InvariantCulture), position, CheckSpec.KeyOf(check.Kind), Tx(check.Message))
            {
                Value = value,
                Expected = check.Kind is CheckKind.EqualTo or CheckKind.NotEqualTo ? check.Text ?? "" : null,
                Pattern = check.Kind == CheckKind.Matches ? check.Text : null,
                Paths = check.Paths.Count == 0 ? null : string.Join('\n', check.Paths),
                Number = check.Number,
                Expect = check.Expect,
                Warning = check.Severity == CheckSeverity.Warning,
                Condition = And(conditionOwner, extraCondition, check.When) is { Length: > 0 } c ? c : null,
                Flow = FlowName(flow),
                BinaryName = binary,
                ScriptFile = scriptFile,
                Arguments = check.Arguments,
            });
        }

        foreach (var page in _project.Pages)
        {
            foreach (var field in page.Fields)
            {
                foreach (var check in field.Checks)
                {
                    Add(check, "[" + field.Id + "]", page.Flow, page.When, field.When, check);
                }
            }
        }

        foreach (var field in UiBlocks.ScreenFields(ui))
        {
            foreach (var check in field.Checks)
            {
                Add(check, "[" + field.Id + "]", ScreenFlow.Both, null, field.When, check);
            }
        }

        foreach (var check in _project.Checks)
        {
            var on = check.On ?? "ready";
            var page = _project.Pages.FirstOrDefault(p => string.Equals(p.Id, on, StringComparison.OrdinalIgnoreCase));
            var flow = page?.Flow ?? ui.Screens?.FirstOrDefault(s => string.Equals(s.Name, on, StringComparison.OrdinalIgnoreCase))?.Flow ?? ScreenFlow.Both;
            Add(check, check.Value ?? "", flow, page?.When, null, check);
        }

        if (rows.Count > 0)
        {
            Report(Severity.Info, CheckCodes.RunsAgainAtStart,
                "The checks run when the user presses Next (modern UI) and again when the install starts, also in a silent install. An error check that fails stops the install with its message; a warning never does.");
            if (ui.Style != UiStyle.Modern)
            {
                Report(Severity.Info, CheckCodes.ClassicStartOnly,
                    "The checks run only when the install starts: the classic UI and a silent install have no Next-time validation.");
            }
        }

        return rows;
    }

    /// <summary>Rows for the steps. Reports problems and skips the step concerned.</summary>
    private List<StepRowSpec> BuildSteps()
    {
        var rows = new List<StepRowSpec>();
        var position = 0;
        var scripts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var uninstallAuto = new List<string>();
        var stays = new List<string>();
        foreach (var step in _project.Steps)
        {
            if (++position > MaxSteps)
            {
                Report(Severity.Error, StepCodes.TooMany, $"Too many steps: at most {MaxSteps} are supported.", step);
                break;
            }

            _at = step;
            var what = $"The step '{step.Id}'";
            var ok = true;
            string source;
            string? target = null;
            string? binary = null, rollbackBinary = null, rollback = null;
            FileInfo? scriptFile = null, rollbackScript = null;
            switch (step.Kind)
            {
                case StepKind.Copy:
                    source = StepPath(step.Target);
                    target = StepPath(step.To ?? "");
                    ok &= CheckStepTarget(step, what, target);
                    break;
                case StepKind.CreateFolder or StepKind.WriteFile or StepKind.Delete:
                    source = StepPath(step.Target);
                    ok &= CheckStepTarget(step, what, source);
                    break;
                case StepKind.Run:
                    var run = ResolveRunFile(step, what, step.Target, step.TargetIsAsset, "run", scripts, out binary, out scriptFile);
                    ok &= run is not null;
                    source = run ?? step.Target;
                    if (step.Rollback is not null)
                    {
                        var undo = ResolveRunFile(step, what, step.Rollback, step.RollbackIsAsset, "rollback", scripts, out rollbackBinary, out rollbackScript);
                        ok &= undo is not null;
                        rollback = step.RollbackIsAsset ? "" : undo;
                    }

                    break;
                default:
                    source = step.Target;
                    break;
            }

            if (step.Kind == StepKind.Run && !step.TargetIsAsset && step.At == StepStage.BeforeFiles && step.On.Any(p => p != StepPhase.Uninstall))
            {
                Report(Severity.Error, StepCodes.RunBeforeFiles,
                    $"{what} runs an installed file in the stage 'beforeFiles', but the product files are not copied yet. Use 'at: afterFiles' (or 'end'), or run a script carried with ${{asset:Name}}.", step);
                ok = false;
            }

            if (step.On.Contains(StepPhase.Upgrade) && FixedProductCode)
            {
                Report(Severity.Warning, StepCodes.UpgradeNeedsMajorUpgrade,
                    $"{what} has 'on: upgrade', but 'product.productCode' is fixed (minor upgrade or patch mode), so there is no major upgrade and the step never runs for it.", step);
            }

            if (step.Kind == StepKind.Delete)
            {
                Report(Severity.Info, StepCodes.DeleteHasNoUndo, $"{what} deletes files and cannot be undone: a rollback or an uninstall does not bring them back.", step);
            }

            if (step.Owns && step.On.Contains(StepPhase.Uninstall))
            {
                uninstallAuto.Add(step.Id);
            }

            if (step.Owns && step.On.Contains(StepPhase.Install) && !step.On.Contains(StepPhase.Upgrade) && !FixedProductCode)
            {
                stays.Add(step.Id);
            }

            if (!ok)
            {
                continue;
            }

            WarnAboutStepProperties(step, what);
            rows.Add(new StepRowSpec("Step" + position.ToString(CultureInfo.InvariantCulture), position, (int)step.At, StepSpec.KeyOf(step.Kind))
            {
                Name = step.Id,
                On = string.Join(',', step.On.Select(p => p.ToString().ToLowerInvariant())),
                Condition = step.When,
                Status = TxN(step.Status),
                FailOnError = step.FailOnError,
                Source = source,
                Target = target,
                Include = step.Include.Count == 0 ? null : string.Join('\n', step.Include),
                Exclude = step.Exclude.Count == 0 ? null : string.Join('\n', step.Exclude),
                Overwrite = step.Overwrite.ToString(),
                Content = step.Content,
                Encoding = step.Encoding.ToString(),
                Arguments = step.Arguments,
                Rollback = rollback,
                RollbackArguments = step.RollbackArguments,
                AsUser = step.AsUser,
                Remove = step.RemoveOnUninstall,
                Binary = binary,
                ScriptFile = scriptFile,
                RollbackBinary = rollbackBinary,
                RollbackScriptFile = rollbackScript,
            });
        }

        _at = null;
        if (rows.Any(r => r.Kind == StepSpec.KeyOf(StepKind.Run) && !r.AsUser && r.Binary is null))
        {
            // The scheduler of the first stage does the check when it finds the property, and clears it for its own turn.
            _rows.Add(MsiTables.CustomAction, NativeCustomActions.ActionRow(StepCheckAction, NativeCustomActions.TypeImmediate, NativeCustomActions.StepScheduleExports[0]));
            _rows.Add(MsiTables.InstallExecuteSequence, StepCheckAction, null, StepCheckSequence);
            _generatedProperties[StepCheckProperty] = "1";
        }

        if (stays.Count > 0)
        {
            Report(Severity.Info, StepCodes.InstallStepStays,
                $"The steps {string.Join(", ", stays.Select(s => "'" + s + "'"))} run in a first install only. An upgrade neither repeats nor undoes what they created: it stays and the new version takes ownership. Add 'upgrade' to 'on' to run a step again.");
        }

        if (uninstallAuto.Count > 0)
        {
            Report(Severity.Info, StepCodes.UninstallAutomatic,
                $"The steps {string.Join(", ", uninstallAuto.Select(s => "'" + s + "'"))} create files or folders, which are removed on uninstall automatically (set 'onUninstall: keep' to leave them). 'on: uninstall' on such a step would only repeat the step during removal.");
        }

        if (rows.Any(r => r.Status is not null) && (_project.Ui ?? UiSpec.Default).Style == UiStyle.None)
        {
            Report(Severity.Info, StepCodes.StatusNotShown, "ui.style is none, so the progress text of the steps is not shown (the steps still run).");
        }

        return rows;
    }

    /// <summary>Warns about properties a step does not get in a repair or removal: those of one installer run, and secrets, which are never saved.</summary>
    private void WarnAboutStepProperties(StepSpec step, string what)
    {
        // The rollback file also runs when the product is removed.
        string?[] texts = step.On.Any(p => p is StepPhase.Repair or StepPhase.Uninstall)
            ? [step.Target, step.To, step.Content, step.Arguments, step.Status, step.Rollback, step.RollbackArguments]
            : [step.Rollback, step.RollbackArguments];
        var text = string.Join('\n', texts.Where(t => t is not null));
        WarnAboutRunProperties(text, $"The texts of the step '{step.Id}'", step);

        var secrets = _project.Pages.SelectMany(p => p.Fields).Concat(UiBlocks.ScreenFields(_project.Ui ?? UiSpec.Default))
            .Where(f => f.Type == FieldType.Password).Select(f => f.Id).Concat(_hiddenProperties).ToHashSet(StringComparer.Ordinal);
        string? Secret(string? value) => AnyPropertyReference().Matches(value ?? "").Select(m => m.Groups[1].Value).FirstOrDefault(secrets.Contains);
        if (step.Kind == StepKind.WriteFile && step.On.Contains(StepPhase.Repair) && step.Overwrite != StepOverwrite.Never && Secret(step.Content) is { } lost)
        {
            Report(Severity.Error, StepCodes.SecretInRepairedFile,
                $"{what} writes the secret [{lost}] in a repair. A secret is never saved, so a repair cannot write the file again. Remove 'repair' from 'on', or use 'overwrite: never' to keep the file.", step);
        }
        else if (Secret(text) is { } name)
        {
            Report(Severity.Warning, StepCodes.SecretNotSaved,
                $"{what} uses the secret [{name}] in a repair or removal. A secret is used in the install it is given to and is never saved, so the step then fails in a repair and is skipped in a removal. Use it in 'on: install' and 'on: upgrade' only.", step);
        }
    }

    /// <summary>The value of the <c>Source</c> (or <c>Rollback</c>) column for a file of <c>run</c>, or null after a reported problem.</summary>
    private string? ResolveRunFile(StepSpec step, string what, string path, bool isAsset, string key, Dictionary<string, string> scripts,
        out string? binary, out FileInfo? file)
    {
        binary = null;
        file = null;
        if (!isAsset)
        {
            var installed = FindFile(path);
            if (installed is null)
            {
                Report(Severity.Error, StepCodes.RunNotInstalled,
                    $"{what} runs '{path}' ('{key}'), which is not among the installed files. The path is relative to the install folder and the file must be part of 'files'. Use ${{asset:Name}} to run a script carried in the installer.", step);
                return null;
            }

            if (!step.AsUser)
            {
                _nativeTargets.Add(($"The file '{path}' ('{key}') of the step '{step.Id}'", installed.Source.RelPath, true, true));
            }

            return InstalledPath(installed);
        }

        var full = UiBlocks.ResolvePath(_project.ProjectDirectory, path);
        if (!File.Exists(full))
        {
            Report(Severity.Error, StepCodes.ScriptFile, $"{what} carries the script '{full}' ('{key}'), but the file was not found. Paths of assets are relative to the YAML file.", step);
            return null;
        }

        file = new FileInfo(full);
        if (file.Length > MaxCheckScriptBytes)
        {
            Report(Severity.Error, StepCodes.ScriptFile, $"{what} carries '{file.Name}' ({file.Length / 1024} KB); a bundled script can be at most {MaxCheckScriptBytes / 1024} KB.", step);
            return null;
        }

        if (!scripts.TryGetValue(full, out binary))
        {
            binary = "InstalloStepScript" + (scripts.Count + 1).ToString(CultureInfo.InvariantCulture);
            scripts[full] = binary;
        }

        return file.Name;
    }

    // A path that a step changes (or deletes) must not be a drive root or one of the folders that hold the system or the users' profiles. Only a path
    // written without a property reference to the content of the user's choice can be judged here; the native action checks the real path at run time.
    // literal paths that are refused when written out (the same list the setup refuses at run time, for the common drive)
    private static readonly string[] RefusedLiteralFolders = [@"C:\Windows", @"C:\Program Files", @"C:\Program Files (x86)", @"C:\Users", @"C:\ProgramData"];

    private bool CheckStepTarget(StepSpec step, string what, string path)
    {
        var text = path.Trim().TrimEnd('\\', '/');
        var refused = text.Length == 2 && text[1] == ':'
            || RefusedRootProperties.Any(p => string.Equals(text, "[" + p + "]", StringComparison.Ordinal))
            || RefusedLiteralFolders.Any(p => string.Equals(text, p, StringComparison.OrdinalIgnoreCase) || text.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase) && p.EndsWith("Windows", StringComparison.OrdinalIgnoreCase));
        if (!refused)
        {
            return true;
        }

        Report(Severity.Error, StepCodes.UnsafeTarget,
            $"{what} works on '{path}', which is a drive root or a system or profile folder. Setup refuses to copy into, write to or delete there. Use a folder of your own, for example [INSTALLDIR] or [ProgramFilesFolder][Manufacturer].", step);
        return false;
    }
}
