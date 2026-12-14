using Installo.Core.Ids;
using Installo.Core.Msi;
using Installo.Core.Transforms;

namespace Installo.Core.Build;

/// <summary>An instance transform could not be created or embedded (INS3191).</summary>
internal sealed class InstanceTransformException(string message, Exception inner) : Exception(message, inner);

/// <summary>Creates the instance transforms of a package and stores them as substorages (the <c>_Storages</c> table) of the MSI.</summary>
/// <remarks>
/// Each transform is the difference between the finished MSI and a copy of it with the instance changes applied, produced with
/// <c>MsiDatabaseGenerateTransform</c> and <c>MsiCreateTransformSummaryInfo</c> like any other transform. Inserting the .mst file into
/// <c>_Storages</c> makes msi.dll store it as an embedded transform, which <c>TRANSFORMS=:name.mst</c> selects at install time.
/// </remarks>
internal static class InstanceTransformWriter
{
    // MSITRANSFORM_VALIDATE_LANGUAGE | MSITRANSFORM_VALIDATE_PRODUCT | MSITRANSFORM_VALIDATE_UPGRADECODE: the transform is only
    // valid for this package, but the version may differ (the changed ProductCode would not pass a strict equal check anyway).
    private const int ValidationFlags = 1 | 2 | 2048;

    /// <summary>Adds one embedded transform per instance to the finished MSI at <paramref name="msiPath"/>.</summary>
    public static void Embed(PackagePlan plan, string msiPath, string intermediateDirectory)
    {
        if (plan.Instances.Count == 0 || plan.InstanceProperty is null)
        {
            return;
        }

        var work = Path.Combine(intermediateDirectory, "installo-inst-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var transforms = new List<(string Name, string File)>();
            foreach (var instance in plan.Instances)
            {
                var changed = Path.Combine(work, instance.Id + ".msi");
                File.Copy(msiPath, changed);
                File.SetAttributes(changed, FileAttributes.Normal);
                using (var edit = MsiDatabase.OpenTransact(changed))
                {
                    ApplyInstanceChanges(edit, instance, plan.InstanceProperty);
                    edit.Commit();
                }

                var transform = Path.Combine(work, instance.StorageName);
                Generate(msiPath, changed, transform);
                FixTimes(transform, plan.Timestamp);
                transforms.Add((instance.StorageName, transform));
            }

            using var db = MsiDatabase.OpenTransact(msiPath);
            foreach (var (name, file) in transforms)
            {
                db.Execute("INSERT INTO `_Storages` (`Name`, `Data`) VALUES (?, ?)", name, new FileInfo(file));
            }

            db.Commit();
        }
        catch (MsiException ex)
        {
            throw new InstanceTransformException(ex.Message, ex);
        }
        finally
        {
            try
            {
                Directory.Delete(work, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Scratch folder stays in the intermediate folder; harmless.
            }
        }
    }

    private static void Generate(string baseMsi, string changedMsi, string transform)
    {
        using var reference = MsiDatabase.OpenReadOnly(baseMsi);
        using var changed = MsiDatabase.OpenReadOnly(changedMsi);
        MsiException.ThrowIfFailed(
            TransformNative.MsiDatabaseGenerateTransform(changed.Handle, reference.Handle, transform, 0, 0),
            "MsiDatabaseGenerateTransform");
        MsiException.ThrowIfFailed(
            TransformNative.MsiCreateTransformSummaryInfo(changed.Handle, reference.Handle, transform, 0, ValidationFlags),
            "MsiCreateTransformSummaryInfo");
    }

    /// <summary>msi.dll stamps the transform summary with the current time; replace it so the MSI is reproducible.</summary>
    private static void FixTimes(string transform, DateTime utc)
    {
        MsiException.ThrowIfFailed(NativeMethods.MsiGetSummaryInformation(new MsiHandle(), transform, 20, out var raw), "MsiGetSummaryInformation");
        using var summary = new SummaryInformation(MsiHandle.FromRaw(raw), true);
        summary.CreateTime = utc;
        summary.LastSaveTime = utc;
        summary.Persist();
    }

    private static void ApplyInstanceChanges(MsiDatabase db, InstanceTransformPlan instance, string instanceProperty)
    {
        db.Execute("UPDATE `Property` SET `Value` = ? WHERE `Property` = 'ProductCode'", instance.ProductCode);
        db.Execute("UPDATE `Property` SET `Value` = ? WHERE `Property` = 'UpgradeCode'", instance.UpgradeCode);
        db.Execute("UPDATE `Property` SET `Value` = ? WHERE `Property` = 'ProductName'", instance.ProductName);
        db.Execute("INSERT INTO `Property` (`Property`, `Value`) VALUES (?, ?)", instanceProperty, instance.Id);

        foreach (var directory in instance.Directories)
        {
            db.Execute("UPDATE `Directory` SET `DefaultDir` = ? WHERE `Directory` = ?", directory.DefaultDir, directory.Directory);
        }

        if (instance.MenuFolder is not null && db.TableExists("Directory"))
        {
            db.Execute("UPDATE `Directory` SET `DefaultDir` = ? WHERE `Directory` = 'ProgramMenuDir'", instance.MenuFolder);
        }

        // New component GUIDs from the old ones and the instance's own UpgradeCode: unique per instance, the same in every build, and the
        // same in every version of the product (like the component GUIDs of the default instance).
        var instanceNamespace = Guid.Parse(instance.UpgradeCode);
        var components = new List<(string Name, string Id)>();
        foreach (var record in db.Query("SELECT `Component`, `ComponentId` FROM `Component`"))
        {
            using (record)
            {
                if (record.GetString(2) is { Length: > 0 } id)
                {
                    components.Add((record.GetString(1)!, id));
                }
            }
        }

        foreach (var (name, id) in components)
        {
            db.Execute("UPDATE `Component` SET `ComponentId` = ? WHERE `Component` = ?", DeterministicGuid.CreateMsiString(instanceNamespace, id.ToUpperInvariant()), name);
        }

        MoveUpgradeRows(db, instance.UpgradeCode);
    }

    /// <summary>The Upgrade table is keyed by UpgradeCode, so its rows are replaced by copies with the instance's UpgradeCode.</summary>
    private static void MoveUpgradeRows(MsiDatabase db, string upgradeCode)
    {
        if (!db.TableExists("Upgrade"))
        {
            return;
        }

        var rows = new List<object?[]>();
        foreach (var record in db.Query("SELECT `UpgradeCode`, `VersionMin`, `VersionMax`, `Language`, `Attributes`, `Remove`, `ActionProperty` FROM `Upgrade`"))
        {
            using (record)
            {
                rows.Add([upgradeCode, record.GetString(2), record.GetString(3), record.GetString(4), record.GetInt32(5), record.GetString(6), record.GetString(7)]);
            }
        }

        db.Execute("DELETE FROM `Upgrade`");
        foreach (var row in rows)
        {
            db.Execute("INSERT INTO `Upgrade` (`UpgradeCode`, `VersionMin`, `VersionMax`, `Language`, `Attributes`, `Remove`, `ActionProperty`) VALUES (?, ?, ?, ?, ?, ?, ?)", row);
        }
    }
}
