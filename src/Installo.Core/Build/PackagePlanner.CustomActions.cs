using Installo.Core.Build.CustomActions;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>User custom actions (<c>customActions:</c> in the YAML file).</summary>
/// <remarks>
/// <para>
/// <see cref="BuildCustomActions"/> adds the Binary and CustomAction rows while the other tables are planned. <see cref="SequenceCustomActions"/> runs
/// after the standard actions were added, so <c>before</c> and <c>after</c> can name any action of the final sequence (standard, Installo or another
/// custom action) and each action gets the first free sequence number next to its neighbour, in YAML order.
/// </para>
/// <para>
/// Kinds: <c>dll</c> is type 1 (DLL in the Binary table), <c>exe</c> type 2 (EXE in the Binary table), <c>setProperty</c> type 51, <c>setDirectory</c>
/// type 35. A <c>dotnet</c> action is a type 1 action of the Installo native DLL: an immediate one calls one of the numbered entry points
/// <c>Installo_ManagedNN</c>, which reads its row of <c>InstalloManagedAction</c>; a deferred one calls <c>Installo_ManagedDeferred</c> and gets the packed
/// assembly through <c>CustomActionData</c>, set by the immediate <c>InstalloManagedSchedule</c> action before InstallInitialize. Either way the native code
/// unpacks the assembly into a fresh folder and runs it in a separate <c>dotnet</c> process, which talks to the MSI session through a private pipe.
/// </para>
/// <para>
/// The <c>data</c> of a deferred <c>dll</c> or <c>exe</c> action becomes a type 51 action <c>&lt;id&gt;_Data</c>, sequenced between InstallValidate and
/// InstallInitialize. Every CustomActionData property is listed in <c>MsiHiddenProperties</c> and the deferred action has the hidden target bit, so the
/// data does not reach the log. These actions get the text as Windows Installer formats it, in every run, so <c>INS4172</c> warns when one that runs as
/// LocalSystem in a repair or uninstall uses a property a user can set. The <c>data</c> of a .NET action is encoded per value, and a repair or
/// uninstall as LocalSystem uses the values saved at first install (pinned.cpp).
/// </para>
/// </remarks>
internal sealed partial class PackagePlanner
{
    private const int CaDll = 1;
    private const int CaExe = 2;
    private const int CaSetDirectory = 35;
    private const int CaSetProperty = 51;
    private const int CaContinue = 64;
    private const int CaRollback = 256;
    private const int CaFirstSequence = 256;
    private const int CaCommit = 512;
    private const int CaDeferred = 1024;
    private const int CaNoImpersonate = 2048;
    private const int CaHideTarget = 8192;

    /// <summary>Number of <c>Installo_ManagedNN</c> entry points the native DLL exports for immediate .NET actions.</summary>
    internal const int ManagedImmediateSlots = 32;

    internal const string ManagedScheduleAction = "InstalloManagedSchedule";
    internal const string ManagedScheduleExport = "Installo_ManagedSchedule";
    internal const string ManagedDeferredExport = "Installo_ManagedDeferred";

    internal static string ManagedImmediateExport(int index) => $"Installo_Managed{index:D2}";

    private readonly HashSet<string> _customActionSequenceNames = new(StringComparer.Ordinal);

    private void BuildCustomActions()
    {
        if (_project.CustomActions.Count == 0)
        {
            return;
        }

        var managedImmediate = 0;
        var needsNativeDll = false;
        foreach (var spec in _project.CustomActions)
        {
            var what = $"The custom action '{spec.Id}'";
            if (spec.Feature is not null && ResolveFeature(spec.Feature, what) is null)
            {
                continue;
            }

            var type = ExecutionFlags(spec);
            switch (spec.Kind)
            {
                case CustomActionKind.Dll:
                case CustomActionKind.Exe:
                    var file = ResolveCustomActionFile(spec, what);
                    if (file is null)
                    {
                        continue;
                    }

                    if (spec.Kind == CustomActionKind.Dll && !CheckCustomActionDll(file, spec, what))
                    {
                        continue;
                    }

                    if (spec.Kind == CustomActionKind.Exe && (spec.Target?.Length ?? 0) > 255)
                    {
                        Report(Severity.Error, CustomActionCodes.TooLong, $"The arguments of {what} are {spec.Target!.Length} characters; the CustomAction table allows 255.", spec);
                        continue;
                    }

                    _rows.Add(MsiTables.Binary, spec.Id, file);
                    _hashedFiles.Add(file.FullName);
                    _rows.Add(MsiTables.CustomAction, spec.Id, (spec.Kind == CustomActionKind.Dll ? CaDll : CaExe) | type, spec.Id, spec.Target, null);
                    break;

                case CustomActionKind.SetProperty:
                case CustomActionKind.SetDirectory:
                    if ((spec.Target?.Length ?? 0) > 255)
                    {
                        Report(Severity.Error, CustomActionCodes.TooLong, $"The value of {what} is {spec.Target!.Length} characters; the CustomAction table allows 255.", spec);
                        continue;
                    }

                    _rows.Add(MsiTables.CustomAction, spec.Id, (spec.Kind == CustomActionKind.SetProperty ? CaSetProperty : CaSetDirectory) | type, spec.Source, spec.Target ?? "", null);
                    break;

                case CustomActionKind.DotNet:
                    var payload = PackManagedAction(spec, what);
                    if (payload is null)
                    {
                        continue;
                    }

                    if (spec.Data is not null && !CheckDeferredText(spec.Data, $"The data of {what}", spec))
                    {
                        continue;
                    }

                    if (spec.Data is not null)
                    {
                        WarnAboutBraces(spec.Data, $"The data of {what}", spec);
                        if (RunsInMaintenance(spec))
                        {
                            WarnAboutRunProperties(spec.Data, $"The data of {what}", spec);
                        }
                    }

                    needsNativeDll = true;
                    _rows.Add(MsiTables.Binary, spec.Id, payload);
                    string? export = null;
                    if (spec.Execute == CustomActionExecution.Immediate)
                    {
                        if (++managedImmediate > ManagedImmediateSlots)
                        {
                            Report(Severity.Error, CustomActionCodes.TooMany, $"At most {ManagedImmediateSlots} immediate .NET custom actions are supported; {what} is one too many. Make some of them deferred.", spec);
                            continue;
                        }

                        export = ManagedImmediateExport(managedImmediate);
                    }

                    _rows.Add(MsiTables.CustomAction, spec.Id, CaDll | type, NativeCustomActions.BinaryName, export ?? ManagedDeferredExport, null);
                    _rows.Add(NativeTables.ManagedAction, spec.Id, export, spec.Id, spec.Target, spec.Data, export is null ? "Yes" : "No");
                    if (export is null)
                    {
                        _hiddenProperties.Add(spec.Id);
                    }

                    break;
            }

            if (spec.Data is not null && spec.Kind != CustomActionKind.DotNet)
            {
                _rows.Add(MsiTables.CustomAction, spec.Id + "_Data", CaSetProperty, spec.Id, spec.Data, null);
                _hiddenProperties.Add(spec.Id);
            }

            CheckCustomActionWarnings(spec, what);
        }

        if (needsNativeDll)
        {
            EnsureNativeDll(CustomActionCodes.HostMissing, ".NET custom actions");
            if (_project.CustomActions.Any(a => a.Kind == CustomActionKind.DotNet && a.Execute != CustomActionExecution.Immediate))
            {
                _rows.Add(MsiTables.CustomAction, ManagedScheduleAction, CaDll, NativeCustomActions.BinaryName, ManagedScheduleExport, null);
                EnsureSettingsActions();
            }
        }
    }

    /// <summary>Custom action type bits for the execution, impersonation, error handling and sequence options of an action.</summary>
    private static int ExecutionFlags(CustomActionSpec spec)
    {
        var type = spec.ContinueOnError ? CaContinue : 0;
        type |= spec.Execute switch
        {
            CustomActionExecution.Deferred => CaDeferred,
            CustomActionExecution.Rollback => CaDeferred | CaRollback,
            CustomActionExecution.Commit => CaDeferred | CaCommit,
            _ => spec.Sequence == CustomActionSequence.Both ? CaFirstSequence : 0,
        };

        if (spec.Execute != CustomActionExecution.Immediate)
        {
            type |= (spec.Impersonate ? 0 : CaNoImpersonate) | CaHideTarget;
        }

        return type;
    }

    private FileInfo? ResolveCustomActionFile(CustomActionSpec spec, string what)
    {
        var path = Path.GetFullPath(Path.IsPathRooted(spec.Source) ? spec.Source : Path.Combine(_project.ProjectDirectory, spec.Source));
        if (File.Exists(path))
        {
            return new FileInfo(path);
        }

        Report(Severity.Error, CustomActionCodes.FileNotFound, $"{what} uses '{spec.Source}', which does not exist ({path}). Paths are relative to the YAML file.", spec);
        return null;
    }

    /// <summary>Checks that the DLL matches the package architecture and exports the entry. Reports and returns false when it does not.</summary>
    private bool CheckCustomActionDll(FileInfo file, CustomActionSpec spec, string what)
    {
        PeExports.Info info;
        try
        {
            info = PeExports.Read(file.FullName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            Report(Severity.Error, CustomActionCodes.BadDll, $"{what}: '{spec.Source}' is not a valid DLL ({ex.Message}).", spec);
            return false;
        }

        if (info.IsManaged)
        {
            Report(Severity.Error, CustomActionCodes.BadDll, $"{what}: '{spec.Source}' is a .NET assembly. Use 'dotnet:' for managed code; 'dll:' runs native exports only.", spec);
            return false;
        }

        // Windows Installer loads a DLL custom action into a custom action server of the package's bitness: x86 for 32-bit packages, x64 or arm64 otherwise.
        var expected = PlatformName switch { "x64" => PeExports.MachineX64, "arm64" => PeExports.MachineArm64, _ => PeExports.MachineX86 };
        if (info.Machine != expected && !(PlatformName == "arm64" && info.Machine == PeExports.MachineArm64X))
        {
            Report(Severity.Error, CustomActionCodes.BadDll,
                $"{what}: '{spec.Source}' is built for {PeExports.MachineName(info.Machine)}, but the package is {PlatformName}. Build the DLL for {PlatformName}.", spec);
            return false;
        }

        if (!info.Exports.Contains(spec.Target!))
        {
            var hint = Parsing.EditDistance.Closest(spec.Target!, info.Exports);
            Report(Severity.Error, CustomActionCodes.BadDll,
                $"{what}: '{spec.Source}' does not export '{spec.Target}'.{(hint is null ? "" : $" Did you mean '{hint}'?")} Export it undecorated (extern \"C\" with a .def file).", spec);
            return false;
        }

        return true;
    }

    private void CheckCustomActionWarnings(CustomActionSpec spec, string what)
    {
        if (spec.Execute != CustomActionExecution.Immediate && !spec.Impersonate && _project.Scope == InstallScope.PerUser)
        {
            Report(Severity.Warning, CustomActionCodes.SystemInPerUser,
                $"{what} runs as LocalSystem, which needs administrator rights, but the package is per-user. Set 'impersonate: true'.", spec);
        }

        if (spec.Execute != CustomActionExecution.Immediate && !spec.Impersonate && _project.Scope != InstallScope.PerUser
            && spec.Kind is CustomActionKind.Dll or CustomActionKind.Exe && RunsInMaintenance(spec)
            && UserSettableReference(spec.Kind == CustomActionKind.Exe ? $"{spec.Data} {spec.Target}" : spec.Data) is { } property)
        {
            Report(Severity.Warning, CustomActionCodes.UserValueInMaintenance,
                $"{what} runs as LocalSystem in a repair or uninstall and gets [{property}] from the command line of that run. A standard user may be able to start a repair and choose the value. Limit the action with 'when: [install]', set 'impersonate: true', or use a 'dotnet' action or a step, which use the value saved at first install.", spec);
        }

        if (spec.Execute == CustomActionExecution.Deferred && spec.Kind is CustomActionKind.Dll or CustomActionKind.Exe or CustomActionKind.DotNet
            && !_project.CustomActions.Any(a => a.Execute == CustomActionExecution.Rollback))
        {
            Report(Severity.Info, CustomActionCodes.NoRollback,
                $"{what} is deferred and the package has no rollback custom action. If it changes the system, add an 'execute: rollback' action placed before it, so a failed install is undone.", spec);
        }
    }

    /// <summary>False when the action runs in a first install only: by its phases, or by a condition that starts with NOT Installed and has no OR.</summary>
    private static bool RunsInMaintenance(CustomActionSpec spec)
    {
        var condition = spec.Condition?.Trim() ?? "";
        return (spec.When.Count == 0 || spec.Feature is not null || spec.When.Any(w => w is ScriptPhase.Repair or ScriptPhase.Uninstall))
            && !(condition.StartsWith("NOT Installed", StringComparison.OrdinalIgnoreCase)
                && condition.Split(' ', '(', ')') is var words && (words.Length == 2 || words[2].Equals("AND", StringComparison.OrdinalIgnoreCase))
                && !words.Any(w => w.ToUpperInvariant() is "OR" or "XOR" or "EQV" or "IMP"));
    }

    /// <summary>
    /// The first property reference a user can influence: a public property (no lower case letter), or a private one that a <c>setProperty</c>
    /// action of the project fills from such a property. Null when there is none.
    /// </summary>
    private string? UserSettableReference(string? text)
    {
        var tainted = new HashSet<string>(StringComparer.Ordinal);
        string? Find(string? value) => value is null ? null : AnyPropertyReference().Matches(value).Select(m => m.Groups[1].Value)
            .FirstOrDefault(n => tainted.Contains(n) || !n.Any(char.IsAsciiLetterLower));
        while (_project.CustomActions.Any(a => a.Kind == CustomActionKind.SetProperty && Find(a.Target) is not null && tainted.Add(a.Source)))
        {
        }

        return Find(text);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\[([A-Za-z_][A-Za-z0-9_.]*)\]")]
    private static partial System.Text.RegularExpressions.Regex AnyPropertyReference();

    /// <summary>Adds the Installo native DLL to the Binary table when no other feature did.</summary>
    private void EnsureNativeDll(string missingCode, string who)
    {
        if (_rows.Rows(MsiTables.Binary).Any(r => (string)r[0]! == NativeCustomActions.BinaryName))
        {
            return;
        }

        var dll = NativeCustomActions.FindDll(PlatformName);
        if (dll is null)
        {
            Report(Severity.Error, missingCode,
                $"{who} need the native custom action DLL for {PlatformName}, which was not found. Build it with src\\Native\\CustomActions\\build-native.ps1 or set {NativeCustomActions.DllDirectoryVariable}.");
            return;
        }

        _rows.Add(MsiTables.Binary, NativeCustomActions.BinaryName, dll);
        _hashedFiles.Add(dll.FullName);
    }

    /// <summary>Packs the assembly folder and the managed host into a scratch file. Reports and returns null on failure.</summary>
    private FileInfo? PackManagedAction(CustomActionSpec spec, string what)
    {
        var assembly = ResolveCustomActionFile(spec, what);
        if (assembly is null)
        {
            return null;
        }

        try
        {
            var runtime = ManagedActionPayload.ReadRuntime(assembly.FullName, spec.DotNetVersion);
            Directory.CreateDirectory(_scratchDirectory);
            var path = Path.Combine(_scratchDirectory, $"installo-managed-{Guid.NewGuid():N}.bin");
            ManagedActionPayload.Pack(assembly.FullName, runtime, path);
            TemporaryFiles.Add(path);
            foreach (var source in ManagedActionPayload.SourceFiles(assembly.FullName))
            {
                _hashedFiles.Add(source);
            }

            return new FileInfo(path);
        }
        catch (ManagedPayloadException ex)
        {
            Report(Severity.Error, ex.Code, $"{what}: {ex.Message}", spec);
            return null;
        }
    }

    /// <summary>Adds the sequence rows of the custom actions. Runs after the standard actions are in the sequence tables.</summary>
    private void SequenceCustomActions()
    {
        if (_project.CustomActions.Count == 0 || HasErrors)
        {
            return;
        }

        var planned = _rows.Rows(MsiTables.CustomAction).Select(r => (string)r[0]!).ToHashSet(StringComparer.Ordinal);
        var specs = _project.CustomActions.Where(s => planned.Contains(s.Id)).ToList();
        var byId = specs.ToDictionary(s => s.Id, StringComparer.Ordinal);
        var done = new HashSet<string>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);

        // Place an action after the custom action it refers to (depth first), so references between custom actions work in any YAML order.
        void Place(CustomActionSpec spec)
        {
            if (done.Contains(spec.Id))
            {
                return;
            }

            if (!visiting.Add(spec.Id))
            {
                Report(Severity.Error, CustomActionCodes.NoSlot, $"The 'before'/'after' references of the custom action '{spec.Id}' form a cycle.", spec);
                return;
            }

            if (spec.After is { } neighbour && byId.TryGetValue(neighbour, out var other))
            {
                Place(other);
            }

            // An action placed before this one shares its gap and takes the lower number, so it goes first.
            foreach (var earlier in specs.Where(s => s.Before == spec.Id))
            {
                Place(earlier);
            }

            if (spec.Kind == CustomActionKind.SetDirectory && !_dirIds.Contains(spec.Source))
            {
                Report(Severity.Error, CustomActionCodes.InvalidPlacement, $"The custom action '{spec.Id}' sets the directory '{spec.Source}', which is not a directory of the package.", spec);
            }
            else
            {
                var condition = CustomActionCondition(spec);
                if (condition?.Length > 255)
                {
                    Report(Severity.Error, CustomActionCodes.TooLong, $"The condition of the custom action '{spec.Id}' is {condition.Length} characters; the sequence tables allow 255.", spec);
                }
                else
                {
                    if (spec.Sequence != CustomActionSequence.Ui)
                    {
                        PlaceInSequence(MsiTables.InstallExecuteSequence, spec, condition, byId);
                    }

                    if (spec.Sequence != CustomActionSequence.Execute)
                    {
                        PlaceInSequence(MsiTables.InstallUISequence, spec, condition, byId);
                    }
                }
            }

            visiting.Remove(spec.Id);
            done.Add(spec.Id);
        }

        foreach (var spec in specs)
        {
            Place(spec);
        }

        // Property setters for CustomActionData and the .NET scheduler: between InstallValidate and InstallInitialize, after every immediate action
        // that may still change a property the data refers to.
        foreach (var spec in specs.Where(s => s.Data is not null && s.Kind != CustomActionKind.DotNet))
        {
            AddSlot(MsiTables.InstallExecuteSequence, spec.Id + "_Data", null, "InstallValidate", before: false, upperBound: "InstallInitialize", spec);
        }

        if (planned.Contains(ManagedScheduleAction))
        {
            AddSlot(MsiTables.InstallExecuteSequence, ManagedScheduleAction, null, "InstallValidate", before: false, upperBound: "InstallInitialize", null);
        }
    }

    private void PlaceInSequence(TableDefinition table, CustomActionSpec spec, string? condition, IReadOnlyDictionary<string, CustomActionSpec> own)
    {
        var immediate = spec.Execute == CustomActionExecution.Immediate;
        var (neighbour, before) = Anchor(spec, own, 0);
        var sequence = AddSlot(table, spec.Id, condition, neighbour, before, upperBound: null, spec);
        if (sequence is null || immediate || table != MsiTables.InstallExecuteSequence)
        {
            return;
        }

        var initialize = SequenceOf(table, "InstallInitialize");
        var finalize = SequenceOf(table, "InstallFinalize");
        if (initialize is not null && finalize is not null && (sequence <= initialize || sequence >= finalize))
        {
            Report(Severity.Error, CustomActionCodes.InvalidPlacement,
                $"The custom action '{spec.Id}' is {spec.Execute.ToString().ToLowerInvariant()}, so it must run between InstallInitialize and InstallFinalize; '{(before ? "before" : "after")}: {neighbour}' puts it at {sequence}.", spec);
        }
    }

    /// <summary>
    /// The action a custom action is placed next to, and whether before it. An action before another custom action of this section takes that
    /// action's own place (that action is sequenced later and gets the next free number), since the gap right before it is usually empty.
    /// </summary>
    private static (string Neighbour, bool Before) Anchor(CustomActionSpec spec, IReadOnlyDictionary<string, CustomActionSpec> own, int depth)
    {
        if (spec.Before is { } target)
        {
            // depth: a cycle of 'before' references is reported by the caller; stop following it here.
            return own.TryGetValue(target, out var other) && depth < own.Count ? Anchor(other, own, depth + 1) : (target, true);
        }

        if (spec.After is not null)
        {
            return (spec.After, false);
        }

        if (spec.Execute == CustomActionExecution.Immediate)
        {
            return ("CostFinalize", false);
        }

        // Uninstall only: before the files are removed, so the product is still complete. Otherwise after the files, registry values and
        // services are in place.
        return spec.When.Count > 0 && spec.When.All(w => w == ScriptPhase.Uninstall) ? ("RemoveFiles", true) : ("PublishProduct", false);
    }

    /// <summary>
    /// Adds a sequence row next to <paramref name="neighbour"/>. The gap between the neighbour and the next action that is not a custom action of this
    /// section is used from its low end, skipping numbers taken by earlier custom actions, so several actions placed next to the same neighbour keep
    /// their YAML order. Returns the number, or null after reporting an error.
    /// </summary>
    private int? AddSlot(TableDefinition table, string action, string? condition, string neighbour, bool before, string? upperBound, CustomActionSpec? spec)
    {
        var used = _rows.Rows(table).Where(r => r[2] is int).ToDictionary(r => (int)r[2]!, r => (string)r[0]!);
        var anchor = SequenceOf(table, neighbour) ?? StandardSequence(table, neighbour);
        if (anchor is null)
        {
            var known = _rows.Rows(table).Select(r => (string)r[0]!).ToList();
            var hint = Parsing.EditDistance.Closest(neighbour, known);
            Report(Severity.Error, CustomActionCodes.InvalidPlacement,
                $"The custom action '{spec?.Id ?? action}' is placed next to '{neighbour}', which is not in the {table.Name} table of this package.{(hint is null ? "" : $" Did you mean '{hint}'?")}", spec);
            return null;
        }

        // Numbers taken by this section's own actions do not bound the gap; every other action does.
        bool IsOwn(int n) => used.TryGetValue(n, out var name) && _customActionSequenceNames.Contains(name);
        int low, high;
        if (before)
        {
            high = anchor.Value;
            low = used.Keys.Where(u => u < high && !IsOwn(u)).DefaultIfEmpty(0).Max();
        }
        else
        {
            low = anchor.Value;
            high = upperBound is not null && (SequenceOf(table, upperBound) ?? StandardSequence(table, upperBound)) is { } bound
                ? bound
                : used.Keys.Where(u => u > low && !IsOwn(u)).DefaultIfEmpty(32767).Min();
        }

        var n = Enumerable.Range(low + 1, Math.Max(0, high - low - 1)).Where(c => !used.ContainsKey(c)).Cast<int?>().FirstOrDefault();
        if (n is null)
        {
            Report(Severity.Error, CustomActionCodes.NoSlot,
                $"There is no free sequence number {(before ? "before" : "after")} '{neighbour}' ({anchor}) in {table.Name} for '{action}'. Place it next to another action.", spec);
            return null;
        }

        _rows.Add(table, action, condition, n.Value);
        _customActionSequenceNames.Add(action);
        return n;
    }

    /// <summary>The suggested number of a standard action that this package does not use (for example AppSearch without searches), or null.</summary>
    private static int? StandardSequence(TableDefinition table, string action)
    {
        var list = table == MsiTables.InstallUISequence ? StandardActions.InstallUISequence : StandardActions.InstallExecuteSequence;
        return list.FirstOrDefault(a => a.Name == action)?.Sequence;
    }

    private int? SequenceOf(TableDefinition table, string action) =>
        _rows.Rows(table).FirstOrDefault(r => (string)r[0]! == action)?[2] as int?;

    /// <summary>The sequence condition: the phases (with the feature state) AND the extra condition. Null when the action always runs.</summary>
    private string? CustomActionCondition(CustomActionSpec spec)
    {
        var feature = spec.Feature;
        var phases = spec.When.Select(phase => phase switch
        {
            ScriptPhase.Install => feature is null ? "NOT Installed" : $"&{feature}=3 AND !{feature}<>3",
            ScriptPhase.Repair => feature is null ? "Installed AND REINSTALL" : $"Installed AND REINSTALL AND &{feature}=3",
            ScriptPhase.Upgrade => $"NOT Installed AND {OlderFoundProperty}" + (feature is null ? "" : $" AND &{feature}=3"),
            _ => (feature is null ? "REMOVE~=\"ALL\"" : $"&{feature}=2 AND !{feature}=3") + (spec.DuringUpgrade ? "" : " AND NOT UPGRADINGPRODUCTCODE"),
        }).ToList();

        if (phases.Count == 0 && feature is not null)
        {
            phases.Add($"&{feature}=3 OR !{feature}=3");
        }

        var phaseCondition = phases.Count switch
        {
            0 => null,
            1 => phases[0],
            _ => string.Join(" OR ", phases.Select(p => $"({p})")),
        };

        var extra = string.IsNullOrWhiteSpace(spec.Condition) ? null : spec.Condition.Trim();
        return (phaseCondition, extra) switch
        {
            (null, null) => null,
            (null, _) => extra,
            (_, null) => phaseCondition,
            _ => $"({phaseCondition}) AND ({extra})",
        };
    }
}
