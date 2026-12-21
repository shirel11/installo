using Installo.Core.Msi.Schema;

namespace Installo.Core.Build.CustomActions;

public static partial class NativeCustomActions
{
    /// <summary>Name of the immediate action that runs the checks when the install starts.</summary>
    public const string ChecksAction = "InstalloChecks";

    /// <summary>Export of <see cref="ChecksAction"/>.</summary>
    public const string ChecksExport = "Installo_Checks";

    /// <summary>
    /// Sequence number of <see cref="ChecksAction"/>: after CostFinalize (1000), so the folders and the feature states exist, and before InstallValidate and
    /// InstallInitialize (1500), so nothing has changed on the machine yet when a check fails.
    /// </summary>
    public const int ChecksSequence = 1015;

    /// <summary>Condition of <see cref="ChecksAction"/>: a first install or an upgrade, not a repair or a removal.</summary>
    public const string ChecksCondition = "NOT Installed";

    /// <summary>Export of the deferred action that runs the steps of every stage.</summary>
    public const string StepExecuteExport = "Installo_StepExecute";

    /// <summary>Export of the rollback action of the steps of every stage.</summary>
    public const string StepRollbackExport = "Installo_StepRollback";

    /// <summary>The stage names, indexed like <see cref="StepRowSpec.Stage"/>.</summary>
    public static IReadOnlyList<string> StepStageNames => ["Before", "After", "End"];

    /// <summary>
    /// Sequence numbers of the three stages (scheduler, rollback and execute use base, base+1, base+2). Before is ahead of RemoveFiles (3500), so it is also
    /// before the product files are removed on uninstall, and before InstallFiles (4000) on install. After is behind InstallFiles and RemoveFolders.
    /// End is just before the commit action's neighbour InstallFinalize (6600), after the scripts (6410 to 6589).
    /// </summary>
    public static IReadOnlyList<int> StepStageSequences => [3400, 4100, 6591];

    private static string StepSchedule(int stage) => $"InstalloStep{StepStageNames[stage]}Schedule";

    private static string StepRollback(int stage) => $"InstalloStep{StepStageNames[stage]}Rollback";

    private static string StepExecute(int stage) => $"InstalloStep{StepStageNames[stage]}Exec";

    /// <summary>The exports of the three step schedulers (<c>Installo_StepBeforeSchedule</c>, ...).</summary>
    public static IReadOnlyList<string> StepScheduleExports => [.. StepStageNames.Select(n => $"Installo_Step{n}Schedule")];

    private static void AddChecksAndSteps(NativeCustomActionSpecs specs, List<object?[]> customActions, List<object?[]> sequence,
        List<object?[]> binary, List<TableRows> tables)
    {
        if (specs.Checks.Count > 0)
        {
            customActions.Add(ActionRow(ChecksAction, TypeImmediate, ChecksExport));
            sequence.Add([ChecksAction, ChecksCondition, ChecksSequence]);
            var rows = new List<object?[]>();
            foreach (var c in specs.Checks.OrderBy(c => c.Position))
            {
                if (c.BinaryName is not null && c.ScriptFile is not null)
                {
                    binary.Add([c.BinaryName, c.ScriptFile]);
                }

                rows.Add([c.Id, c.Position.ToString(System.Globalization.CultureInfo.InvariantCulture), c.Kind, Null(c.Value), Null(c.Expected), Null(c.Pattern), Null(c.Paths),
                    c.Number == 0 ? null : c.Number.ToString(System.Globalization.CultureInfo.InvariantCulture), c.Expect ? "Yes" : "No", c.Warning ? "Warning" : "Error",
                    c.Message, Null(c.Condition), c.Flow, c.BinaryName, Null(c.Arguments)]);
            }

            tables.Add(new TableRows(NativeTables.Check, rows, true));
        }

        if (specs.Steps.Count > 0)
        {
            foreach (var stage in specs.Steps.Select(s => s.Stage).Append(0).Append(1).Distinct().Order())
            {
                var seq = StepStageSequences[stage];
                customActions.Add(ActionRow(StepSchedule(stage), TypeImmediate, $"Installo_Step{StepStageNames[stage]}Schedule"));
                customActions.Add(ActionRow(StepRollback(stage), TypeRollback, StepRollbackExport));
                customActions.Add(ActionRow(StepExecute(stage), TypeDeferred, StepExecuteExport));
                sequence.Add([StepSchedule(stage), null, seq]);
                sequence.Add([StepRollback(stage), $"{StepRollback(stage)}<>\"\"", seq + 1]);
                sequence.Add([StepExecute(stage), $"{StepExecute(stage)}<>\"\"", seq + 2]);
            }

            var rows = new List<object?[]>();
            foreach (var s in specs.Steps.OrderBy(s => s.Position))
            {
                if (s.Binary is not null && s.ScriptFile is not null)
                {
                    binary.Add([s.Binary, s.ScriptFile]);
                }

                if (s.RollbackBinary is not null && s.RollbackScriptFile is not null)
                {
                    binary.Add([s.RollbackBinary, s.RollbackScriptFile]);
                }

                rows.Add([s.Id, s.Name, s.Stage.ToString(System.Globalization.CultureInfo.InvariantCulture), s.Position.ToString(System.Globalization.CultureInfo.InvariantCulture), s.On, s.Kind,
                    Null(s.Condition), Null(s.Status), s.FailOnError ? "Yes" : "No", s.Source, Null(s.Target), Null(s.Include), Null(s.Exclude), s.Overwrite, Null(s.Content),
                    s.Encoding, Null(s.Arguments), Null(s.Rollback), Null(s.RollbackArguments), s.AsUser ? "Yes" : "No", s.Remove ? "Yes" : "No", s.Binary, s.RollbackBinary]);
            }

            tables.Add(new TableRows(NativeTables.Step, rows, true));
        }
    }

    private static string? Null(string? text) => string.IsNullOrEmpty(text) ? null : text;

    private static void ValidateChecksAndSteps(NativeCustomActionSpecs specs, List<string> problems)
    {
        foreach (var c in specs.Checks)
        {
            CheckControl(problems, "check", c.Id, "Value", c.Value, expanded: false);
            CheckControl(problems, "check", c.Id, "Message", c.Message, expanded: false);
            CheckControl(problems, "check", c.Id, "Arguments", c.Arguments, expanded: false);
            CheckControl(problems, "check", c.Id, "Expected", c.Expected, expanded: false);
            if (!IsIdentifier(c.Id))
            {
                problems.Add($"The check id '{c.Id}' is not a valid MSI identifier.");
            }
        }

        foreach (var s in specs.Steps)
        {
            if (!IsIdentifier(s.Id) || s.Name.Length is 0 or > 32 || !s.Name.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-'))
            {
                problems.Add($"The step '{s.Name}' (row {s.Id}) has an invalid identifier.");
            }

            foreach (var (column, text) in new[] { ("Source", s.Source), ("Target", s.Target), ("Content", s.Content), ("Arguments", s.Arguments), ("Rollback", s.Rollback), ("RollbackArguments", s.RollbackArguments), ("Status", s.Status) })
            {
                CheckControl(problems, "step", s.Id, column, text, expanded: true);
            }
        }
    }
}
