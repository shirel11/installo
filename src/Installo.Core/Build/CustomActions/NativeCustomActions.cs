using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using System.Xml.XPath;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build.CustomActions;

/// <summary>Rows for one MSI table, as plain values the builder can insert (strings, ints, null, or a <see cref="FileInfo"/> for a Binary stream).</summary>
/// <param name="Table">Table definition (use it to create the table and its <c>_Validation</c> rows when <paramref name="IsCustomTable"/> is true).</param>
/// <param name="Rows">Rows; each array has one value per column in definition order.</param>
/// <param name="IsCustomTable">True for the <c>Installo*</c> tables that are not part of the standard MSI schema.</param>
public sealed record TableRows(TableDefinition Table, IReadOnlyList<object?[]> Rows, bool IsCustomTable)
{
    /// <summary>Gets the table name.</summary>
    public string Name => Table.Name;
}

/// <summary>Everything the builder must add to a package to use the native custom actions.</summary>
/// <param name="Tables">Tables with rows, in a safe insertion order (Binary, CustomAction, sequence, then the custom tables).</param>
public sealed record NativeCustomActionPlan(IReadOnlyList<TableRows> Tables)
{
    /// <summary>True when no feature was requested (and so no rows exist).</summary>
    public bool IsEmpty => Tables.Count == 0;

    /// <summary>Gets the rows of a table by name, or null.</summary>
    public TableRows? Find(string tableName) => Tables.FirstOrDefault(t => t.Name == tableName);
}

/// <summary>
/// Authoring helper for the native custom action DLL (<c>src/Native/CustomActions</c>). It turns feature specs into the
/// Binary, CustomAction, InstallExecuteSequence and property-table rows; it does not touch the builder.
/// </summary>
/// <remarks>
/// Per feature there are three actions plus a table: an immediate scheduler (reads the table, checks component action state,
/// sets the CustomActionData properties), a deferred rollback action and a deferred execute action (both
/// no-impersonate, so they run as SYSTEM). One shared commit action deletes the rollback journals after a successful install.
/// </remarks>
public static partial class NativeCustomActions
{
    /// <summary>File name of the DLL.</summary>
    public const string DllFileName = "Installo.CustomActions.dll";

    /// <summary>Name of the Binary table row that holds the DLL.</summary>
    public const string BinaryName = "InstalloCustomActions";

    /// <summary>Environment variable that overrides the folder searched by <see cref="FindDll"/> (it holds x86, x64 and arm64 subfolders).</summary>
    public const string DllDirectoryVariable = "INSTALLO_NATIVE_CA_DIR";

    /// <summary>Custom action type: DLL from Binary table, immediate.</summary>
    public const int TypeImmediate = 1;

    /// <summary>Custom action type bit <c>msidbCustomActionTypeHideTarget</c> (0x2000): the Target is not written to the log.</summary>
    public const int HideTarget = 0x2000;

    /// <summary>Custom action type: DLL from Binary table, deferred, no impersonation, hidden target (1 + 1024 + 2048 + 8192).</summary>
    public const int TypeDeferred = 1 | 1024 | 2048 | HideTarget;

    /// <summary>Custom action type: DLL from Binary table, rollback, deferred, no impersonation, hidden target (1 + 256 + 1024 + 2048 + 8192).</summary>
    public const int TypeRollback = 1 | 256 | 1024 | 2048 | HideTarget;

    /// <summary>Custom action type: DLL from Binary table, commit, deferred, no impersonation, hidden target (1 + 512 + 1024 + 2048 + 8192).</summary>
    public const int TypeCommit = 1 | 512 | 1024 | 2048 | HideTarget;

    /// <summary>Custom action type: DLL from Binary table, deferred, impersonating the installing user, hidden target (1 + 1024 + 8192). For CurrentUser features.</summary>
    public const int TypeDeferredUser = 1 | 1024 | HideTarget;

    /// <summary>Custom action type: DLL from Binary table, rollback, deferred, impersonating the installing user, hidden target (1 + 256 + 1024 + 8192).</summary>
    public const int TypeRollbackUser = 1 | 256 | 1024 | HideTarget;

    /// <summary>Custom action type: DLL from Binary table, commit, deferred, impersonating the installing user, hidden target (1 + 512 + 1024 + 8192).</summary>
    public const int TypeCommitUser = 1 | 512 | 1024 | HideTarget;

    /// <summary>Name of the commit action and of the property that carries its data.</summary>
    public const string CommitAction = "InstalloCommit";

    /// <summary>Export of the commit action.</summary>
    public const string CommitExport = "Installo_Commit";

    /// <summary>Sequence number of the commit action (just before <c>InstallFinalize</c> at 6600).</summary>
    public const int CommitSequence = 6590;

    /// <summary>Name of the immediate action that proposes the folder of the installed older version (see <see cref="NativeCustomActionSpecs.InheritInstallLocation"/>).</summary>
    public const string InheritInstallDirAction = "InstalloInheritInstallDir";

    /// <summary>Export of <see cref="InheritInstallDirAction"/>.</summary>
    public const string InheritInstallDirExport = "Installo_InheritInstallDir";

    /// <summary>
    /// Sequence number of <see cref="InheritInstallDirAction"/> in the UI and execute sequences: after FindRelatedProducts (25), before AppSearch (50),
    /// LaunchConditions (100) and CostInitialize (800), which is where INSTALLDIR is resolved.
    /// </summary>
    public const int InheritInstallDirSequence = 30;

    /// <summary>
    /// Condition of <see cref="InheritInstallDirAction"/>: an older version was found, the caller did not give INSTALLDIR and this is a first install of this
    /// package. An INSTALLDIR on the command line (or set by the UI before the sequence) therefore always wins.
    /// </summary>
    public const string InheritInstallDirCondition = "INSTALLO_OLDER_FOUND AND NOT INSTALLDIR AND NOT Installed";

    private static readonly Regex Identifier = new("^[A-Za-z_][A-Za-z0-9_.]*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>The features: name, table, first sequence number (scheduler, rollback and execute use base, base+1, base+2).</summary>
    private sealed record Feature(string Name, TableDefinition Table, int Sequence, bool User = false)
    {
        /// <summary>Commit action of a feature that runs as the installing user (it cleans that user's rollback journal).</summary>
        public string Commit => $"Installo{Name}Commit";

        public string Schedule => $"Installo{Name}Schedule";

        public string Rollback => $"Installo{Name}Rollback";

        public string Execute => $"Installo{Name}Exec";
    }

    // Order matters: rights and reservations must exist before InstallServices (5800); the task comes after StartServices (5900).
    private static readonly Feature ServiceRight = new("ServiceRight", NativeTables.ServiceRight, 5710);
    private static readonly Feature UrlAcl = new("UrlAcl", NativeTables.UrlAcl, 5720);
    private static readonly Feature Firewall = new("Firewall", NativeTables.Firewall, 5730);
    private static readonly Feature JsonEdit = new("JsonEdit", NativeTables.JsonEdit, 5740);
    private static readonly Feature XmlEdit = new("XmlEdit", NativeTables.XmlEdit, 5745);
    private static readonly Feature ScheduledTask = new("ScheduledTask", NativeTables.ScheduledTask, 5950);
    private static readonly Feature Iis = new("Iis", NativeTables.Iis, 5780);

    private static readonly Feature Certificate = new("Certificate", NativeTables.Certificate, 5760);
    private static readonly Feature UserCertificate = new("UserCertificate", NativeTables.UserCertificate, 5770, User: true);

    // SQL scripts: both features read the same table. The install and repair scripts run after InstallFiles and before InstallServices (so the
    // database exists when a service starts); the uninstall scripts run before RemoveFiles (3500), so an installed script file is still on disk.
    private static readonly Feature Sql = new("Sql", NativeTables.Sql, 5790);
    private static readonly Feature SqlRemove = new("SqlRemove", NativeTables.Sql, 3450);

    // Drivers: after InstallServices (5800) and before StartServices (5900), so a service of the product finds its driver.
    private static readonly Feature Driver = new("Driver", NativeTables.Driver, 5810);

    private static readonly Feature[] Features = [ServiceRight, UrlAcl, Firewall, JsonEdit, XmlEdit, Certificate, UserCertificate, Iis, ScheduledTask, Sql, SqlRemove, Driver];

    /// <summary>
    /// Names of the properties that carry <c>CustomActionData</c> (the deferred, rollback and commit actions of the plan). They must be listed in
    /// <c>MsiHiddenProperties</c>: their values hold the formatted settings, which can include secrets, and must not be written to the log.
    /// </summary>
    /// <param name="plan">A plan returned by <see cref="Build"/>.</param>
    public static IReadOnlyList<string> HiddenPropertyNames(NativeCustomActionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan.Find("CustomAction")?.Rows
            .Where(r => r[1] is int type && (type & 1024) != 0)
            .Select(r => (string)r[0]!)
            .ToList() ?? [];
    }

    /// <summary>Names of every function the DLL must export (what <c>CustomAction.Target</c> refers to).</summary>
    public static IReadOnlyList<string> ExportedFunctionNames { get; } =
        [.. Features.SelectMany(f => new[] { $"Installo_{f.Name}Schedule", $"Installo_{f.Name}Execute", $"Installo_{f.Name}Rollback" }),
            .. Features.Where(f => f.User).Select(f => $"Installo_{f.Name}Commit"), CommitExport, InheritInstallDirExport,
            ChecksExport, StepExecuteExport, StepRollbackExport, .. StepScheduleExports,
            .. Enumerable.Range(1, PackagePlanner.ManagedImmediateSlots).Select(PackagePlanner.ManagedImmediateExport),
            PackagePlanner.ManagedScheduleExport, PackagePlanner.ManagedDeferredExport,
            PackagePlanner.ScriptScheduleExport, PackagePlanner.ScriptExecuteExport, PackagePlanner.SettingsExecuteExport, PackagePlanner.SettingsRollbackExport];

    /// <summary>
    /// Finds the built DLL for a package platform. Search order: <c>%INSTALLO_NATIVE_CA_DIR%\&lt;platform&gt;</c>,
    /// <c>&lt;app base&gt;\native\&lt;platform&gt;</c>, then <c>src\Native\CustomActions\bin\&lt;platform&gt;</c> in any parent folder of the app base
    /// (the layout produced by <c>build-native.ps1</c>).
    /// </summary>
    /// <param name="platform">Package platform: <c>x86</c>, <c>x64</c> or <c>arm64</c> (case-insensitive).</param>
    /// <returns>The DLL, or <see langword="null"/> when it has not been built.</returns>
    public static FileInfo? FindDll(string platform)
    {
        var folder = NormalizePlatform(platform);
        var candidates = new List<string>();
        var overrideDir = Environment.GetEnvironmentVariable(DllDirectoryVariable);
        if (!string.IsNullOrWhiteSpace(overrideDir))
        {
            candidates.Add(Path.Combine(overrideDir, folder, DllFileName));
        }

        candidates.Add(Path.Combine(AppContext.BaseDirectory, "native", folder, DllFileName));
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            candidates.Add(Path.Combine(dir.FullName, "src", "Native", "CustomActions", "bin", folder, DllFileName));
        }

        var found = candidates.FirstOrDefault(File.Exists);
        return found is null ? null : new FileInfo(found);
    }

    /// <summary>Builds the rows for the requested features.</summary>
    /// <param name="specs">The features.</param>
    /// <param name="dll">The DLL for the package platform (see <see cref="FindDll"/>). It becomes the value of the Binary row.</param>
    /// <returns>The rows to add; empty when no feature was requested (the DLL is then not embedded).</returns>
    /// <exception cref="ArgumentException">A spec is invalid.</exception>
    /// <exception cref="FileNotFoundException">Features were requested but <paramref name="dll"/> does not exist.</exception>
    public static NativeCustomActionPlan Build(NativeCustomActionSpecs specs, FileInfo dll)
    {
        ArgumentNullException.ThrowIfNull(specs);
        ArgumentNullException.ThrowIfNull(dll);

        var problems = Validate(specs);
        if (problems.Count > 0)
        {
            throw new ArgumentException(problems[0]);
        }

        var rowsByFeature = new List<(Feature Feature, List<object?[]> Rows)>
        {
            (ServiceRight, [.. specs.ServiceRights.Select(Row)]),
            (UrlAcl, [.. specs.UrlAcls.Select(Row)]),
            (Firewall, [.. specs.FirewallRules.Select(Row)]),
            (JsonEdit, [.. specs.JsonEdits.Select(Row)]),
            (XmlEdit, [.. specs.XmlEdits.Select(Row)]),
            (Certificate, [.. specs.Certificates.Where(c => !c.CurrentUser).Select(c => c.ToRow())]),
            (UserCertificate, [.. specs.Certificates.Where(c => c.CurrentUser).Select(c => c.ToRow())]),
            (ScheduledTask, [.. specs.ScheduledTasks.Select(Row)]),
            (Iis, [.. specs.IisItems.Select(Row)]),
            (Driver, [.. specs.Drivers.Select(Row)]),
        };

        // One table serves two features: install and repair scripts, and uninstall scripts (which run earlier in the sequence).
        List<object?[]> sqlRows = [.. specs.SqlScripts.Select(Row)];
        if (specs.SqlScripts.Any(s => s.Phases.Contains("install") || s.Phases.Contains("repair")))
        {
            rowsByFeature.Add((Sql, sqlRows));
        }

        if (specs.SqlScripts.Any(s => s.Phases.Contains("uninstall")))
        {
            rowsByFeature.Add((SqlRemove, sqlRows));
        }

        rowsByFeature.RemoveAll(f => f.Rows.Count == 0);
        if (rowsByFeature.Count == 0 && !specs.InheritInstallLocation && specs.Checks.Count == 0 && specs.Steps.Count == 0)
        {
            return new NativeCustomActionPlan([]);
        }

        if (!dll.Exists)
        {
            throw new FileNotFoundException(
                $"The native custom action DLL was not found at '{dll.FullName}'. Build it with src\\Native\\CustomActions\\build-native.ps1.",
                dll.FullName);
        }

        var customActions = new List<object?[]>();
        var sequence = new List<object?[]>();
        foreach (var (feature, _) in rowsByFeature)
        {
            customActions.Add(ActionRow(feature.Schedule, TypeImmediate, $"Installo_{feature.Name}Schedule"));
            customActions.Add(ActionRow(feature.Rollback, feature.User ? TypeRollbackUser : TypeRollback, $"Installo_{feature.Name}Rollback"));
            customActions.Add(ActionRow(feature.Execute, feature.User ? TypeDeferredUser : TypeDeferred, $"Installo_{feature.Name}Execute"));

            // Scheduler first, then the rollback action, then the execute action (rollback must precede the work it undoes).
            // The deferred rows only run when the scheduler found work: it sets the property named like the action.
            sequence.Add([feature.Schedule, null, feature.Sequence]);
            sequence.Add([feature.Rollback, $"{feature.Rollback}<>\"\"", feature.Sequence + 1]);
            sequence.Add([feature.Execute, $"{feature.Execute}<>\"\"", feature.Sequence + 2]);
            if (feature.User)
            {
                // The user commit action deletes that user's rollback journal after a successful install.
                customActions.Add(ActionRow(feature.Commit, TypeCommitUser, $"Installo_{feature.Name}Commit"));
                sequence.Add([feature.Commit, $"{feature.Commit}<>\"\"", feature.Sequence + 3]);
            }
        }

        // Steps save values and keep a journal too, so a package with steps only needs it as well.
        if (rowsByFeature.Count > 0 || specs.Steps.Count > 0)
        {
            customActions.Add(CommitActionRow);
            sequence.Add(CommitSequenceRow);
        }

        List<object?[]> uiSequence = [];
        if (specs.InheritInstallLocation)
        {
            // Immediate, in both sequences: the UI sequence for dialogs, the execute sequence for silent installs.
            customActions.Add(ActionRow(InheritInstallDirAction, TypeImmediate, InheritInstallDirExport));
            sequence.Add([InheritInstallDirAction, InheritInstallDirCondition, InheritInstallDirSequence]);
            uiSequence.Add([InheritInstallDirAction, InheritInstallDirCondition, InheritInstallDirSequence]);
        }

        var extraBinary = new List<object?[]>();
        var extraTables = new List<TableRows>();
        AddChecksAndSteps(specs, customActions, sequence, extraBinary, extraTables);

        var tables = new List<TableRows>
        {
            new(MsiTables.Binary, [[BinaryName, dll], .. specs.SqlScripts.Where(s => s.BinaryName is not null).Select(s => new object?[] { s.BinaryName, s.ScriptFile }),
                .. specs.SqlScripts.Where(s => s.RollbackBinaryName is not null).Select(s => new object?[] { s.RollbackBinaryName, s.RollbackScriptFile }), .. extraBinary], false),
            new(MsiTables.CustomAction, customActions, false),
            new(MsiTables.InstallExecuteSequence, sequence, false),
        };
        if (uiSequence.Count > 0)
        {
            tables.Add(new TableRows(MsiTables.InstallUISequence, uiSequence, false));
        }

        tables.AddRange(rowsByFeature.DistinctBy(f => f.Feature.Table.Name).Select(f => new TableRows(f.Feature.Table, f.Rows, true)));
        tables.AddRange(extraTables);
        return new NativeCustomActionPlan(tables);
    }

    internal static object?[] CommitActionRow => ActionRow(CommitAction, TypeCommit, CommitExport);

    internal static object?[] CommitSequenceRow => [CommitAction, $"{CommitAction}<>\"\"", CommitSequence];

    internal static object?[] ActionRow(string action, int type, string export) => [action, type, BinaryName, export, null];

    // How each column of the native tables reaches the deferred action (see ScanTemplate in common.cpp):
    //   expanded: [PROPERTY] references are replaced at install time (from the values saved at first install when the product is repaired).
    //   path:     a file path; only one [#FileKey] reference is allowed.
    //   literal:  copied unchanged, a [PROPERTY] there would never be replaced, so it is an error.
    /// <summary>Columns whose <c>[PROPERTY]</c> references are expanded by the deferred action (the C++ side lists the same names in <c>KindOf</c>).</summary>
    public static IReadOnlyList<string> ExpandedColumns { get; } = ["Value", "Description", "RemoteAddresses", "LocalAddresses", "Account", "Url", "PhysicalPath", "Bindings", "Server", "Database", "User"];

    /// <summary>Columns that hold a path: plain text or one <c>[#FileKey]</c> reference.</summary>
    public static IReadOnlyList<string> PathColumns { get; } = ["File", "Program"];

    private static readonly Regex ReferenceLike = new(@"\[(?:[#$!%][A-Za-z_][A-Za-z0-9_.]*|[A-Z_][A-Z0-9_.]*|ProductName|Manufacturer|ProductVersion|ProductCode|UpgradeCode|ProductLanguage|[A-Za-z0-9]+Folder)\]", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    internal static readonly Regex EnvironmentReference = new(@"\[%[^\]]*\]", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex FileKeyOnly = new(@"^\[#[A-Za-z_][A-Za-z0-9_.]*\]$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Checks the text of every spec: no control character that the data channel to the deferred actions cannot carry (U+001E, U+001F and
    /// the rest below U+0020 except tab, CR and LF), no <c>[PROPERTY]</c> reference in a column that is never expanded, and only a
    /// <c>[#FileKey]</c> reference in a path column.
    /// </summary>
    /// <param name="specs">The features to author.</param>
    /// <returns>One message per problem; empty when everything is fine.</returns>
    public static IReadOnlyList<string> Validate(NativeCustomActionSpecs specs)
    {
        ArgumentNullException.ThrowIfNull(specs);
        var problems = new List<string>();
        void Literal(string what, string id, string column, string? text) => CheckLiteral(problems, what, id, column, text);
        void Path(string what, string id, string column, string? text) => CheckPath(problems, what, id, column, text);
        void Expanded(string what, string id, string column, string? text) => CheckControl(problems, what, id, column, text, expanded: true);

        foreach (var s in specs.FirewallRules)
        {
            Literal("firewall rule", s.Id, "Name", s.Name);
            Expanded("firewall rule", s.Id, "Description", s.Description);
            Path("firewall rule", s.Id, "Program", s.Program);
            Literal("firewall rule", s.Id, "Port", s.Port);
            Expanded("firewall rule", s.Id, "RemoteAddresses", s.RemoteAddresses);
            Expanded("firewall rule", s.Id, "LocalAddresses", s.LocalAddresses);
            Literal("firewall rule", s.Id, "IcmpTypes", s.IcmpTypes);
            Literal("firewall rule", s.Id, "Service", s.Service);
        }

        foreach (var s in specs.ServiceRights)
        {
            Expanded("service right", s.Id, "Account", s.Account);
        }

        foreach (var s in specs.UrlAcls)
        {
            Expanded("URL reservation", s.Id, "Url", s.Url);
            Expanded("URL reservation", s.Id, "Account", s.Account);
            Literal("URL reservation", s.Id, "Sddl", s.Sddl);
        }

        foreach (var s in specs.ScheduledTasks)
        {
            Literal("scheduled task", s.Id, "TaskPath", s.TaskPath);
            Literal("scheduled task", s.Id, "Definition", s.DefinitionXml);
        }

        foreach (var s in specs.JsonEdits)
        {
            Path("JSON edit", s.Id, "File", s.File);
            Literal("JSON edit", s.Id, "Pointer", s.Pointer);
            Expanded("JSON edit", s.Id, "Value", s.Value);
        }

        foreach (var s in specs.XmlEdits)
        {
            Path("XML edit", s.Id, "File", s.File);
            Literal("XML edit", s.Id, "XPath", s.XPath);
            Expanded("XML edit", s.Id, "Value", s.Value);
            Literal("XML edit", s.Id, "Namespaces", s.Namespaces);
        }

        foreach (var s in specs.Certificates)
        {
            Literal("certificate", s.Id, "Name", s.Name);
            Literal("certificate", s.Id, "Store", s.Store);
            Literal("certificate", s.Id, "PasswordProperty", s.PasswordProperty);
        }

        ValidateChecksAndSteps(specs, problems);
        ValidateIis(specs, problems);
        ValidateDrivers(specs, problems);
        foreach (var s in specs.SqlScripts)
        {
            Literal("SQL script", s.Id, "Connection", s.Connection);
            Expanded("SQL script", s.Id, "Server", s.Server);
            Expanded("SQL script", s.Id, "Database", s.Database);
            Expanded("SQL script", s.Id, "User", s.User);
            Literal("SQL script", s.Id, "PasswordProperty", s.PasswordProperty);
            Literal("SQL script", s.Id, "Binary", s.BinaryName);
            Path("SQL script", s.Id, "File", s.InstalledFile);
            Literal("SQL script", s.Id, "Name", s.Name);
            Literal("SQL script", s.Id, "RollbackBinary", s.RollbackBinaryName);
            Literal("SQL script", s.Id, "Version", s.Version);
            Literal("SQL script", s.Id, "VersionTable", s.VersionTable);
        }

        return problems;
    }

    private static bool HasControlCharacter(string text) => text.Any(c => c < ' ' && c is not ('\t' or '\r' or '\n'));

    private static void CheckControl(List<string> problems, string what, string id, string column, string? text, bool expanded)
    {
        if (text is null)
        {
            return;
        }

        if (HasControlCharacter(text))
        {
            problems.Add($"The {what} '{id}' has a control character (such as U+001F) in {column}, which cannot be passed to the installer actions.");
        }
        else if (expanded && text.Any(c => c is '\uE000' or '\uE001'))
        {
            problems.Add($"The {what} '{id}' has a private-use character (U+E000 or U+E001) in {column}, which the installer actions use internally.");
        }
        else if (expanded && EnvironmentReference.Match(text) is { Success: true } env)
        {
            problems.Add($"The {what} '{id}' has the environment reference {env.Value} in {column}. Environment references are not allowed in native action values: " +
                         "they would be resolved again during a repair started by a standard user. Use a property instead.");
        }
    }

    private static void CheckLiteral(List<string> problems, string what, string id, string column, string? text)
    {
        CheckControl(problems, what, id, column, text, expanded: false);
        if (text is not null && ReferenceLike.Match(text) is { Success: true } match)
        {
            problems.Add($"The {what} '{id}' has the reference {match.Value} in {column}, which is not expanded. Property references are expanded only in values, descriptions, remote addresses, URLs and accounts; " +
                         "file paths take a [#FileKey] reference. Write the text without the reference.");
        }
    }

    private static void CheckPath(List<string> problems, string what, string id, string column, string? text)
    {
        CheckControl(problems, what, id, column, text, expanded: false);
        if (text is not null && text.Contains('[') && !FileKeyOnly.IsMatch(text))
        {
            problems.Add($"The {what} '{id}' has '{text}' in {column}. A path may only be a plain path or a single [#FileKey] reference of an installed file.");
        }
    }

    private static string NormalizePlatform(string platform) => platform.ToLowerInvariant() switch
    {
        "x86" or "win32" => "x86",
        "x64" or "amd64" => "x64",
        "arm64" => "arm64",
        _ => throw new ArgumentException($"Unknown platform '{platform}' (use x86, x64 or arm64).", nameof(platform)),
    };

    private static object?[] Row(FirewallRuleSpec s)
    {
        Check(s.Id, s.Component, "firewall rule");
        Required(s.Name, "Name", s.Id);
        var icmp = s.Protocol is FirewallProtocol.IcmpV4 or FirewallProtocol.IcmpV6;
        if (string.IsNullOrWhiteSpace(s.Program) && string.IsNullOrWhiteSpace(s.Port) && string.IsNullOrWhiteSpace(s.Service) && !icmp
            && string.IsNullOrWhiteSpace(s.RemoteAddresses))
        {
            throw Invalid(s.Id, "needs a program, a port, a service, an ICMP protocol or remote addresses");
        }

        if (!string.IsNullOrWhiteSpace(s.Port) && s.Protocol is not (FirewallProtocol.Tcp or FirewallProtocol.Udp))
        {
            throw Invalid(s.Id, "sets a port, so the protocol must be TCP or UDP");
        }

        if (!string.IsNullOrWhiteSpace(s.IcmpTypes) && !icmp)
        {
            throw Invalid(s.Id, "sets ICMP types, so the protocol must be ICMPv4 or ICMPv6");
        }

        if (s.EdgeTraversal && (s.Direction != FirewallDirection.In || !s.Allow))
        {
            throw Invalid(s.Id, "allows edge traversal, which needs an inbound allow rule");
        }

        if (s.Profiles == 0 || (s.Profiles & ~FirewallProfiles.All) != 0)
        {
            throw Invalid(s.Id, "has an invalid profile set");
        }

        var interfaces = s.InterfaceTypes.Split(',', StringSplitOptions.TrimEntries);
        if (!(interfaces is ["All"] || interfaces.All(i => i is "Lan" or "Wireless" or "RemoteAccess")))
        {
            throw Invalid(s.Id, "has invalid interface types (use All, or a comma list of Lan, Wireless, RemoteAccess)");
        }

        var profiles = s.Profiles == FirewallProfiles.All
            ? "All"
            : string.Join(',', Enum.GetValues<FirewallProfiles>().Where(p => p != FirewallProfiles.All && s.Profiles.HasFlag(p)));
        var protocol = s.Protocol switch
        {
            FirewallProtocol.Tcp => "TCP",
            FirewallProtocol.Udp => "UDP",
            FirewallProtocol.IcmpV4 => "ICMPv4",
            FirewallProtocol.IcmpV6 => "ICMPv6",
            _ => "Any",
        };
        return [s.Id, s.Component, s.Name, s.Description, s.Program, s.Port, protocol, s.Direction.ToString(), s.Allow ? "Allow" : "Block", profiles, s.RemoteAddresses,
            s.IcmpTypes, s.Service, s.LocalAddresses, s.InterfaceTypes, s.EdgeTraversal ? "Yes" : "No"];
    }

    private static object?[] Row(ServiceRightSpec s)
    {
        Check(s.Id, s.Component, "service right");
        Required(s.Account, "Account", s.Id);
        var right = s.Right == AccountRight.BatchLogon ? "SeBatchLogonRight" : "SeServiceLogonRight";
        return [s.Id, s.Component, s.Account, right];
    }

    private static object?[] Row(UrlAclSpec s)
    {
        Check(s.Id, s.Component, "URL reservation");
        Required(s.Url, "Url", s.Id);
        if (!(s.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            || !s.Url.EndsWith('/'))
        {
            throw Invalid(s.Id, "needs a URL that starts with http:// or https:// and ends with '/'");
        }

        if (string.IsNullOrWhiteSpace(s.Account) && string.IsNullOrWhiteSpace(s.Sddl))
        {
            throw Invalid(s.Id, "needs an account or an SDDL string");
        }

        return [s.Id, s.Component, s.Url, s.Account, s.Rights.ToString(), s.Sddl];
    }

    private static object?[] Row(ScheduledTaskSpec s)
    {
        Check(s.Id, s.Component, "scheduled task");
        Required(s.TaskPath, "TaskPath", s.Id);
        Required(s.DefinitionXml, "DefinitionXml", s.Id);
        if (s.TaskPath.EndsWith('\\'))
        {
            throw Invalid(s.Id, "has a task path without a task name");
        }

        try
        {
            XDocument.Parse(s.DefinitionXml);
        }
        catch (System.Xml.XmlException e)
        {
            throw Invalid(s.Id, $"has task XML that is not well formed ({e.Message})");
        }

        return [s.Id, s.Component, s.TaskPath, s.DefinitionXml];
    }

    private static object?[] Row(JsonEditSpec s)
    {
        Check(s.Id, s.Component, "JSON edit");
        Required(s.File, "File", s.Id);
        if (!s.Pointer.StartsWith('/'))
        {
            throw Invalid(s.Id, "needs a JSON pointer that starts with '/'");
        }

        switch (s.ValueType)
        {
            case JsonValueType.Number when !double.TryParse(s.Value.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _):
                throw Invalid(s.Id, $"has '{s.Value}', which is not a number");
            case JsonValueType.Boolean when !s.Value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) && !s.Value.Trim().Equals("false", StringComparison.OrdinalIgnoreCase):
                throw Invalid(s.Id, $"has '{s.Value}', which is not true or false");
            case JsonValueType.Json:
                try
                {
                    JsonDocument.Parse(s.Value, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }).Dispose();
                }
                catch (JsonException e)
                {
                    throw Invalid(s.Id, $"has a JSON fragment that does not parse ({e.Message})");
                }

                break;
        }

        return [s.Id, s.Component, s.File, s.Pointer, s.Value, s.ValueType.ToString(), EditAction(s.Id, s.Action)];
    }

    private static object?[] Row(XmlEditSpec s)
    {
        Check(s.Id, s.Component, "XML edit");
        Required(s.File, "File", s.Id);
        Required(s.XPath, "XPath", s.Id);
        try
        {
            XPathExpression.Compile(s.XPath);
        }
        catch (XPathException e)
        {
            throw Invalid(s.Id, $"has an XPath that does not compile ({e.Message})");
        }

        return [s.Id, s.Component, s.File, s.XPath, s.Value, s.Namespaces, EditAction(s.Id, s.Action)];
    }

    private static string EditAction(string id, string action) =>
        action is "Set" or "Ensure" or "Add" or "Remove" ? action : throw Invalid(id, $"has action '{action}': use Set, Ensure, Add or Remove");

    private static object?[] Row(SqlScriptRowSpec s)
    {
        Check(s.Id, s.Component, "SQL script");
        if (s.BinaryName is not null && !IsIdentifier(s.BinaryName))
        {
            throw Invalid(s.Id, $"has the binary name '{s.BinaryName}', which is not a valid MSI identifier");
        }

        if (s.RollbackBinaryName is not null && !IsIdentifier(s.RollbackBinaryName))
        {
            throw Invalid(s.Id, $"has the rollback binary name '{s.RollbackBinaryName}', which is not a valid MSI identifier");
        }

        return s.ToRow();
    }

    private static void Check(string id, string component, string what)
    {
        if (!IsIdentifier(id))
        {
            throw new ArgumentException($"The {what} id '{id}' is not a valid MSI identifier (letters, digits, '_' and '.', at most 72 characters).");
        }

        if (!IsIdentifier(component))
        {
            throw new ArgumentException($"The component '{component}' of {what} '{id}' is not a valid MSI identifier.");
        }
    }

    private static bool IsIdentifier(string value) => value is { Length: > 0 and <= 72 } && Identifier.IsMatch(value);

    private static void Required(string? value, string name, string id)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw Invalid(id, $"needs a value for {name}");
        }
    }

    private static ArgumentException Invalid(string id, string message) => new($"'{id}' {message}.");
}
