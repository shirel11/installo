using System.Text;
using System.Text.Json;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Transforms;

namespace Installo.Cli.Sandbox;

/// <summary>The optional steps of a Sandbox test: <c>--modify</c> (remove and add features) and <c>--rollback</c> (forced failure).</summary>
/// <param name="Remove">Ids of the optional features that the modify step removes and adds back.</param>
/// <param name="Files">Long file names of the components that only those features install.</param>
internal sealed record SandboxModifyPlan(IReadOnlyList<string> Remove, IReadOnlyList<string> Files);

/// <summary>Plans the modify and rollback steps on the host and holds the PowerShell that runs them in the Sandbox.</summary>
internal static class SandboxMatrix
{
    /// <summary>Data file with the features to remove and the files that must disappear with them.</summary>
    public const string ModifyFileName = "modify.json";

    /// <summary>Transform that adds the forced failure; the script applies it with <c>TRANSFORMS=</c>.</summary>
    public const string RollbackFileName = "rollback.mst";

    /// <summary>Step names in the results.</summary>
    public const string ModifyRemoveStep = "modify-remove", ModifyAddStep = "modify-add", RollbackStep = "rollback";

    /// <summary>The msiexec exit code of a rolled back install (ERROR_INSTALL_FAILURE), which the rollback step expects.</summary>
    public const int RollbackExitCode = 1603;

    /// <summary>
    /// Chooses what the modify step removes: the optional (not required, not disabled) features, from the project features when given,
    /// otherwise from the Feature table of the MSI. Returns null with a reason when the package has no more than one feature or no optional one.
    /// </summary>
    public static SandboxModifyPlan? PlanModify(string msi, IReadOnlyList<FeatureSpec>? projectFeatures, out string reason)
    {
        reason = "";
        var set = MsiFeatures.Read(msi);
        IReadOnlyList<string> optional;
        if (projectFeatures is { Count: > 0 })
        {
            if (projectFeatures.Count < 2)
            {
                reason = "the project has only one feature";
                return null;
            }

            // Only ids that exist in the built MSI: the project can be newer than the MSI.
            var inMsi = set.Features.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
            optional = projectFeatures.Where(f => !f.Required && inMsi.Contains(f.Id)).Select(f => f.Id).ToList();
        }
        else
        {
            if (set.Features.Count < 2)
            {
                reason = "the package has only one feature";
                return null;
            }

            optional = set.OptionalFeatureIds;
        }

        if (optional.Count == 0)
        {
            reason = "the package has no optional feature (every feature is required)";
            return null;
        }

        return new SandboxModifyPlan(optional, set.FilesOnlyIn(optional));
    }

    /// <summary>The JSON the script reads: <c>{ "remove": [ids], "files": [names] }</c>.</summary>
    public static string BuildModifyJson(SandboxModifyPlan plan) =>
        JsonSerializer.Serialize(new { remove = plan.Remove, files = plan.Files });

    /// <summary>Creates <c>rollback.mst</c> for <paramref name="msi"/> in the work folder. Throws <see cref="InvalidOperationException"/> when it cannot be built.</summary>
    public static void WriteRollbackTransform(string workFolder, string msi)
    {
        var diagnostics = TransformBuilder.Create(new TransformRequest(msi, Path.Combine(workFolder, RollbackFileName))
        {
            ForceRollback = true,
            Scope = TransformScope.Exact,
        });
        if (diagnostics.FirstOrDefault(d => d.Severity == Core.Diagnostics.Severity.Error) is { } error)
        {
            throw new InvalidOperationException($"The rollback test could not prepare its transform ({error.Code}): {error.Message}");
        }
    }

    /// <summary>Writes the data files for the enabled steps into the work folder.</summary>
    public static void Write(string workFolder, string msi, SandboxModifyPlan? modify, bool rollback)
    {
        if (modify is not null)
        {
            File.WriteAllText(Path.Combine(workFolder, ModifyFileName), BuildModifyJson(modify), new UTF8Encoding(false));
        }

        if (rollback)
        {
            WriteRollbackTransform(workFolder, msi);
        }
    }

    /// <summary>Script lines run after the install step: remove the optional features, then add them back.</summary>
    public const string ModifyScript = """
            # --modify: remove the optional features, then add them back.
            $modifyPlan = Get-Content -LiteralPath (Join-Path $root 'modify.json') -Raw -Encoding UTF8 | ConvertFrom-Json
            $modifyIds = (@($modifyPlan.remove) -join ',')
            Invoke-Step -Name 'modify-remove' -MsiArguments ('/i "' + $msi + '" REMOVE="' + $modifyIds + '"') -LogName 'modify-remove.log'
            $modifyRemoveOk = ($script:lastExit -eq 0) -or ($script:lastExit -eq 3010)
            $afterRemove = Get-Snapshot
            $goneFiles = @($installed | Where-Object { $_.StartsWith('file:') -and -not $afterRemove.Contains($_) })
            $stillThere = @()
            if ($modifyRemoveOk) {
                $stillThere = @($installed | Where-Object { $_.StartsWith('file:') -and $afterRemove.Contains($_) -and (@($modifyPlan.files) -contains [System.IO.Path]::GetFileName($_.Substring(5))) })
            }
            Invoke-Step -Name 'modify-add' -MsiArguments ('/i "' + $msi + '" ADDLOCAL="' + $modifyIds + '"') -LogName 'modify-add.log'
            $afterAdd = Get-Snapshot
            $notRestored = @($goneFiles | Where-Object { -not $afterAdd.Contains($_) })
            $modifyInfo = [pscustomobject]@{
                removed = [string[]]@($modifyPlan.remove)
                filesGone = [string[]]@($goneFiles)
                stillPresent = [string[]]@($stillThere)
                notRestored = [string[]]@($notRestored)
            }
        """;

    /// <summary>
    /// Script lines run after the final snapshot: install on the clean machine with a transform that fails the install late,
    /// and compare the machine before and after.
    /// </summary>
    public const string RollbackScript = """
            # --rollback: a late forced failure must leave the machine as it was.
            $rbBefore = Get-Snapshot
            Invoke-Step -Name 'rollback' -MsiArguments ('/i "' + $msi + '" TRANSFORMS="' + (Join-Path $root 'rollback.mst') + '"' + $propArgs) -LogName 'rollback.log'
            $rbLog = Join-Path $logs 'rollback.log'
            $rbTriggered = $false
            if (Test-Path -LiteralPath $rbLog) {
                $rbTriggered = [bool](Select-String -LiteralPath $rbLog -Pattern 'InstalloForceRollback returned|Action=InstalloForceRollback' -Quiet)
            }
            $rbAfter = Get-Snapshot
            $rbLeft = @($rbAfter | Where-Object { -not $rbBefore.Contains($_) } | Sort-Object)
            $rollbackInfo = [pscustomobject]@{
                triggered = [bool]$rbTriggered
                leftovers = [string[]]@($rbLeft)
            }
        """;

    /// <summary>Script lines that add the optional results to <c>$result</c> before it is written.</summary>
    public static string ResultScript(bool modify, bool rollback)
    {
        var sb = new StringBuilder();
        if (modify)
        {
            sb.Append("if ($null -ne $modifyInfo) { $result | Add-Member -NotePropertyName modify -NotePropertyValue $modifyInfo }\n");
        }

        if (rollback)
        {
            sb.Append("if ($null -ne $rollbackInfo) { $result | Add-Member -NotePropertyName rollback -NotePropertyValue $rollbackInfo }\n");
        }

        return sb.ToString();
    }
}
