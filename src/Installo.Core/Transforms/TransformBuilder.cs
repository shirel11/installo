using System.Text.RegularExpressions;
using Installo.Core.Diagnostics;
using Installo.Core.Msi;

namespace Installo.Core.Transforms;

/// <summary>Which products a transform may be applied to. Written into the transform summary as validation flags.</summary>
public enum TransformScope
{
    /// <summary>Same language, ProductCode, UpgradeCode and ProductVersion (first three fields). The safest choice.</summary>
    Exact,
    /// <summary>Same language and UpgradeCode: any version of the product family.</summary>
    Family,
    /// <summary>No validation. The transform applies to any package it is given.</summary>
    None,
}

/// <summary>What a transform should change.</summary>
/// <param name="BaseMsi">The package the transform applies to.</param>
/// <param name="OutputMst">Where to write the transform.</param>
public sealed record TransformRequest(string BaseMsi, string OutputMst)
{
    /// <summary>Public properties to set (an empty value removes the property).</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Properties { get; init; } = [];

    /// <summary>A hand-edited copy of <see cref="BaseMsi"/> to diff against it. Other changes are applied on top of it.</summary>
    public string? FromMsi { get; init; }

    /// <summary>Features to disable (their install level becomes 0).</summary>
    public IReadOnlyList<string> DisabledFeatures { get; init; } = [];

    /// <summary>Which products the transform validates against.</summary>
    public TransformScope Scope { get; init; } = TransformScope.Exact;

    /// <summary>
    /// Adds a deferred custom action that fails right before InstallFinalize on a first install, so the install rolls back
    /// (msiexec exit code 1603). Used by <c>installo test --rollback</c>; see <see cref="TransformBuilder.ForcedFailureAction"/>.
    /// </summary>
    public bool ForceRollback { get; init; }

    /// <summary>Feature install levels to set (0 disables a feature, 1 installs it by default).</summary>
    public IReadOnlyList<KeyValuePair<string, int>> FeatureLevels { get; init; } = [];

    /// <summary>Registry values to change, or to add in a new component of the first top-level feature.</summary>
    public IReadOnlyList<Model.TransformRegistryValue> SetRegistry { get; init; } = [];

    /// <summary>Registry values of the package to remove.</summary>
    public IReadOnlyList<Model.TransformRegistryValue> RemoveRegistry { get; init; } = [];

    /// <summary>Shortcut names (the long name in the Shortcut table) to remove.</summary>
    public IReadOnlyList<string> RemoveShortcuts { get; init; } = [];

    /// <summary>Files (path below the install folder, or a file name) whose component gets the condition 0, so they are not installed.</summary>
    public IReadOnlyList<string> DisableFiles { get; init; } = [];

    /// <summary>True when the request changes nothing.</summary>
    internal bool IsEmpty => Properties.Count == 0 && DisabledFeatures.Count == 0 && FromMsi is null && !ForceRollback && FeatureLevels.Count == 0
        && SetRegistry.Count == 0 && RemoveRegistry.Count == 0 && RemoveShortcuts.Count == 0 && DisableFiles.Count == 0;
}

/// <summary>Creates transforms with <c>MsiDatabaseGenerateTransform</c> and <c>MsiCreateTransformSummaryInfo</c>.</summary>
public static partial class TransformBuilder
{
    // MSITRANSFORM_VALIDATE_* flags.
    private const int ValidateLanguage = 1, ValidateProduct = 2, ValidateUpdate = 32,
        ValidateEqual = 256, ValidateUpgradeCode = 2048;

    // MSITRANSFORM_ERROR_* flags that are suppressed when the transform is applied: none, so that a transform applied
    // to the wrong package fails loudly instead of silently half-applying.
    private const int NoSuppressedErrors = 0;

    /// <summary>Name of the custom action that <see cref="TransformRequest.ForceRollback"/> adds.</summary>
    public const string ForcedFailureAction = "InstalloForceRollback";

    // Type 34 (run an exe, working directory from the Directory table) + msidbCustomActionTypeInScript (deferred, 1024).
    // Impersonated, so it works for per-user and per-machine installs. A non-zero exit code fails the action.
    private const int ForcedFailureType = 34 | 1024;

    [GeneratedRegex("^[A-Z_][A-Z0-9_.]*$")]
    private static partial Regex PublicName();

    /// <summary>True when <paramref name="name"/> is a public property name (no lower case letters).</summary>
    public static bool IsPublicPropertyName(string name) => PublicName().IsMatch(name);

    /// <summary>The validation flags for a scope.</summary>
    internal static int ValidationFlags(TransformScope scope) => scope switch
    {
        TransformScope.Exact => ValidateLanguage | ValidateProduct | ValidateUpgradeCode | ValidateUpdate | ValidateEqual,
        TransformScope.Family => ValidateLanguage | ValidateUpgradeCode,
        _ => 0,
    };

    /// <summary>Writes the transform. Returns diagnostics; the transform exists only when none is an error.</summary>
    public static IReadOnlyList<Diagnostic> Create(TransformRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var found = new List<Diagnostic>();
        if (!File.Exists(request.BaseMsi))
        {
            return [Error(TransformCodes.Unreadable, $"The MSI was not found: {request.BaseMsi}")];
        }

        if (request.FromMsi is not null && !File.Exists(request.FromMsi))
        {
            return [Error(TransformCodes.Unreadable, $"The --from MSI was not found: {request.FromMsi}")];
        }

        if (request.IsEmpty)
        {
            return [Error(TransformCodes.InvalidRequest, "Nothing to change. Use --set PROPERTY=value, --disable-feature <feature> or --from <customized.msi>.")];
        }

        string work = Path.Combine(Path.GetTempPath(), "installo-mst-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string modified = Path.Combine(work, "modified.msi");
            File.Copy(request.FromMsi ?? request.BaseMsi, modified);
            File.SetAttributes(modified, FileAttributes.Normal);

            using (MsiDatabase reference = MsiDatabase.OpenReadOnly(request.BaseMsi))
            using (MsiDatabase edit = MsiDatabase.OpenTransact(modified))
            {
                ApplyEdits(request, reference, edit, found);
                if (found.Any(d => d.Severity == Severity.Error))
                {
                    return found;
                }

                edit.Commit();
            }

            using (MsiDatabase reference = MsiDatabase.OpenReadOnly(request.BaseMsi))
            using (MsiDatabase changed = MsiDatabase.OpenReadOnly(modified))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(request.OutputMst))!);
                if (File.Exists(request.OutputMst))
                {
                    File.Delete(request.OutputMst);
                }

                uint rc = TransformNative.MsiDatabaseGenerateTransform(changed.Handle, reference.Handle, request.OutputMst, 0, 0);
                if (rc == TransformNative.ErrorNoData)
                {
                    found.Add(Error(TransformCodes.NoChanges, "The modified database has no differences from the original, so no transform was written."));
                    return found;
                }

                MsiException.ThrowIfFailed(rc, "MsiDatabaseGenerateTransform");
                MsiException.ThrowIfFailed(
                    TransformNative.MsiCreateTransformSummaryInfo(
                        changed.Handle, reference.Handle, request.OutputMst, NoSuppressedErrors, ValidationFlags(request.Scope)),
                    "MsiCreateTransformSummaryInfo");
            }
        }
        catch (MsiException ex)
        {
            found.Add(Error(TransformCodes.Unreadable, ex.Message));
        }
        catch (IOException ex)
        {
            found.Add(Error(TransformCodes.Unreadable, ex.Message));
        }
        finally
        {
            try
            {
                Directory.Delete(work, true);
            }
            catch (IOException)
            {
            }
        }

        return found;
    }

    private static Diagnostic Error(string code, string message) => new(code, Severity.Error, message);

    private static void ApplyEdits(TransformRequest request, MsiDatabase reference, MsiDatabase edit, List<Diagnostic> found)
    {
        var properties = ReadColumn(reference, "Property", "Property", "Value");
        var secure = new HashSet<string>(
            (properties.GetValueOrDefault("SecureCustomProperties") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            StringComparer.Ordinal);
        var actionText = ReadActionText(reference);

        if (request.ForceRollback)
        {
            AddForcedFailure(reference, edit, found);
        }

        foreach (var (name, value) in request.Properties)
        {
            if (!IsPublicPropertyName(name))
            {
                found.Add(Error(TransformCodes.InvalidPropertyName,
                    $"'{name}' is not a public property. Only properties without lower case letters (for example LICENSEKEY, ARPNOREMOVE) can be set from outside the package; use upper case."));
                continue;
            }

            bool exists = properties.ContainsKey(name);
            if (!exists)
            {
                found.Add(new Diagnostic(TransformCodes.PropertyUnknown, Severity.Warning,
                    $"{name} is not defined in the MSI. The transform adds it, but it only has an effect if something in the package reads it (a condition, a formatted string or a custom action)."));
            }

            if (!secure.Contains(name) && actionText.Any(t => t.Contains('[' + name + ']', StringComparison.Ordinal)))
            {
                found.Add(new Diagnostic(TransformCodes.PropertyNotSecure, Severity.Warning,
                    $"{name} is used by a custom action but is not listed in SecureCustomProperties. In an elevated or managed install the value is ignored and the action sees the default. Add {name} to the package's SecureCustomProperties (in Installo, declare it under 'properties:')."));
            }

            if (value.Length == 0)
            {
                found.Add(new Diagnostic(TransformCodes.PropertyRemoved, Severity.Info,
                    $"{name} has an empty value; the transform removes the property because the Property table cannot hold empty values."));
                if (exists)
                {
                    edit.Execute("DELETE FROM `Property` WHERE `Property` = ?", name);
                }
            }
            else if (edit.Query("SELECT `Property` FROM `Property` WHERE `Property` = ?", name).Any(r => { r.Dispose(); return true; }))
            {
                edit.Execute("UPDATE `Property` SET `Value` = ? WHERE `Property` = ?", value, name);
            }
            else
            {
                edit.Execute("INSERT INTO `Property` (`Property`, `Value`) VALUES (?, ?)", name, value);
            }
        }

        if (request.DisabledFeatures.Count > 0 || request.FeatureLevels.Count > 0)
        {
            var features = ReadColumn(reference, "Feature", "Feature", "Level");
            foreach (var (feature, level) in request.FeatureLevels)
            {
                if (!features.ContainsKey(feature))
                {
                    found.Add(Error(TransformCodes.FeatureNotFound,
                        $"The feature '{feature}' does not exist. Features in this MSI: {string.Join(", ", features.Keys.Order())}."));
                    continue;
                }

                edit.Execute("UPDATE `Feature` SET `Level` = ? WHERE `Feature` = ?", level, feature);
            }

            foreach (string feature in request.DisabledFeatures)
            {
                if (!features.ContainsKey(feature))
                {
                    found.Add(Error(TransformCodes.FeatureNotFound,
                        $"The feature '{feature}' does not exist. Features in this MSI: {string.Join(", ", features.Keys.Order())}."));
                    continue;
                }

                edit.Execute("UPDATE `Feature` SET `Level` = 0 WHERE `Feature` = ?", feature);
            }
        }

        ApplyTableEdits(request, reference, edit, found);
    }

    /// <summary>
    /// Adds <see cref="ForcedFailureAction"/> to CustomAction and to InstallExecuteSequence one step before InstallFinalize
    /// (condition <c>NOT Installed</c>). It runs when the script executes, after InstallFiles and the registry writes, so the
    /// failure makes Windows Installer roll everything back.
    /// </summary>
    private static void AddForcedFailure(MsiDatabase reference, MsiDatabase edit, List<Diagnostic> found)
    {
        const string sequenceTable = "InstallExecuteSequence";
        int? finalize = null;
        if (reference.TableExists(sequenceTable))
        {
            foreach (MsiRecord record in reference.Query("SELECT `Sequence` FROM `InstallExecuteSequence` WHERE `Action` = 'InstallFinalize'"))
            {
                using (record)
                {
                    finalize = record.GetInt32(1);
                }
            }
        }

        if (finalize is not { } at || at < 2)
        {
            found.Add(Error(TransformCodes.InvalidRequest, "The MSI has no InstallFinalize row with a sequence number in InstallExecuteSequence, so a failure cannot be placed before it."));
            return;
        }

        if (!edit.TableExists("CustomAction"))
        {
            edit.Execute(Installo.Core.Msi.Schema.MsiTables.CustomAction.ToCreateSql());
        }

        edit.Execute("INSERT INTO `CustomAction` (`Action`, `Type`, `Source`, `Target`) VALUES (?, ?, ?, ?)",
            ForcedFailureAction, ForcedFailureType, "TARGETDIR", "[SystemFolder]cmd.exe /c exit 1");
        edit.Execute("INSERT INTO `InstallExecuteSequence` (`Action`, `Condition`, `Sequence`) VALUES (?, ?, ?)",
            ForcedFailureAction, "NOT Installed", at - 1);
    }

    /// <summary>Reads two columns of a table as key to value (the value may be null text as empty).</summary>
    private static Dictionary<string, string> ReadColumn(MsiDatabase db, string table, string key, string value)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!db.TableExists(table))
        {
            return map;
        }

        foreach (MsiRecord record in db.Query($"SELECT `{key}`, `{value}` FROM `{table}`"))
        {
            using (record)
            {
                map[record.GetString(1) ?? ""] = record.GetString(2) ?? "";
            }
        }

        return map;
    }

    /// <summary>Source and Target text of every custom action, where property references like [NAME] appear.</summary>
    private static List<string> ReadActionText(MsiDatabase db)
    {
        var texts = new List<string>();
        if (!db.TableExists("CustomAction"))
        {
            return texts;
        }

        foreach (MsiRecord record in db.Query("SELECT `Source`, `Target` FROM `CustomAction`"))
        {
            using (record)
            {
                texts.Add((record.GetString(1) ?? "") + "|" + (record.GetString(2) ?? ""));
            }
        }

        return texts;
    }
}
