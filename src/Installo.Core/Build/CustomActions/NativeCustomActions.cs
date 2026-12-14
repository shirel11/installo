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
public static class NativeCustomActions
{
    /// <summary>File name of the DLL.</summary>
    public const string DllFileName = "Installo.CustomActions.dll";

    /// <summary>Name of the Binary table row that holds the DLL.</summary>
    public const string BinaryName = "InstalloCustomActions";

    /// <summary>Environment variable that overrides the folder searched by <see cref="FindDll"/> (it holds x86, x64 and arm64 subfolders).</summary>
    public const string DllDirectoryVariable = "INSTALLO_NATIVE_CA_DIR";

    /// <summary>Custom action type: DLL from Binary table, immediate.</summary>
    public const int TypeImmediate = 1;

    /// <summary>Custom action type: DLL from Binary table, deferred, no impersonation (1 + 1024 + 2048).</summary>
    public const int TypeDeferred = 1 | 1024 | 2048;

    /// <summary>Custom action type: DLL from Binary table, rollback, deferred, no impersonation (1 + 256 + 1024 + 2048).</summary>
    public const int TypeRollback = 1 | 256 | 1024 | 2048;

    /// <summary>Custom action type: DLL from Binary table, commit, deferred, no impersonation (1 + 512 + 1024 + 2048).</summary>
    public const int TypeCommit = 1 | 512 | 1024 | 2048;

    /// <summary>Name of the commit action and of the property that carries its data.</summary>
    public const string CommitAction = "InstalloCommit";

    /// <summary>Export of the commit action.</summary>
    public const string CommitExport = "Installo_Commit";

    /// <summary>Sequence number of the commit action (just before <c>InstallFinalize</c> at 6600).</summary>
    public const int CommitSequence = 6590;

    private static readonly Regex Identifier = new("^[A-Za-z_][A-Za-z0-9_.]*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>The features: name, table, first sequence number (scheduler, rollback and execute use base, base+1, base+2).</summary>
    private sealed record Feature(string Name, TableDefinition Table, int Sequence)
    {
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

    private static readonly Feature[] Features = [ServiceRight, UrlAcl, Firewall, JsonEdit, XmlEdit, ScheduledTask];

    /// <summary>Names of every function the DLL must export (what <c>CustomAction.Target</c> refers to).</summary>
    public static IReadOnlyList<string> ExportedFunctionNames { get; } =
        [.. Features.SelectMany(f => new[] { $"Installo_{f.Name}Schedule", $"Installo_{f.Name}Execute", $"Installo_{f.Name}Rollback" }), CommitExport];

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

        var rowsByFeature = new List<(Feature Feature, List<object?[]> Rows)>
        {
            (ServiceRight, [.. specs.ServiceRights.Select(Row)]),
            (UrlAcl, [.. specs.UrlAcls.Select(Row)]),
            (Firewall, [.. specs.FirewallRules.Select(Row)]),
            (JsonEdit, [.. specs.JsonEdits.Select(Row)]),
            (XmlEdit, [.. specs.XmlEdits.Select(Row)]),
            (ScheduledTask, [.. specs.ScheduledTasks.Select(Row)]),
        };
        rowsByFeature.RemoveAll(f => f.Rows.Count == 0);
        if (rowsByFeature.Count == 0)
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
            customActions.Add(ActionRow(feature.Rollback, TypeRollback, $"Installo_{feature.Name}Rollback"));
            customActions.Add(ActionRow(feature.Execute, TypeDeferred, $"Installo_{feature.Name}Execute"));

            // Scheduler first, then the rollback action, then the execute action (rollback must precede the work it undoes).
            // The deferred rows only run when the scheduler found work: it sets the property named like the action.
            sequence.Add([feature.Schedule, null, feature.Sequence]);
            sequence.Add([feature.Rollback, $"{feature.Rollback}<>\"\"", feature.Sequence + 1]);
            sequence.Add([feature.Execute, $"{feature.Execute}<>\"\"", feature.Sequence + 2]);
        }

        customActions.Add(ActionRow(CommitAction, TypeCommit, CommitExport));
        sequence.Add([CommitAction, $"{CommitAction}<>\"\"", CommitSequence]);

        var tables = new List<TableRows>
        {
            new(MsiTables.Binary, [[BinaryName, dll]], false),
            new(MsiTables.CustomAction, customActions, false),
            new(MsiTables.InstallExecuteSequence, sequence, false),
        };
        tables.AddRange(rowsByFeature.Select(f => new TableRows(f.Feature.Table, f.Rows, true)));
        return new NativeCustomActionPlan(tables);
    }

    private static object?[] ActionRow(string action, int type, string export) => [action, type, BinaryName, export, null];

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
        if (string.IsNullOrWhiteSpace(s.Program) && string.IsNullOrWhiteSpace(s.Port))
        {
            throw Invalid(s.Id, "needs a program or a port");
        }

        if (!string.IsNullOrWhiteSpace(s.Port) && s.Protocol == FirewallProtocol.Any)
        {
            throw Invalid(s.Id, "sets a port, so the protocol must be TCP or UDP");
        }

        if (s.Profiles == 0 || (s.Profiles & ~FirewallProfiles.All) != 0)
        {
            throw Invalid(s.Id, "has an invalid profile set");
        }

        var profiles = s.Profiles == FirewallProfiles.All
            ? "All"
            : string.Join(',', Enum.GetValues<FirewallProfiles>().Where(p => p != FirewallProfiles.All && s.Profiles.HasFlag(p)));
        var protocol = s.Protocol switch { FirewallProtocol.Tcp => "TCP", FirewallProtocol.Udp => "UDP", _ => "Any" };
        return [s.Id, s.Component, s.Name, s.Description, s.Program, s.Port, protocol, s.Direction.ToString(), s.Allow ? "Allow" : "Block", profiles, s.RemoteAddresses];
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

        return [s.Id, s.Component, s.File, s.Pointer, s.Value, s.ValueType.ToString()];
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

        return [s.Id, s.Component, s.File, s.XPath, s.Value, s.Namespaces];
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
