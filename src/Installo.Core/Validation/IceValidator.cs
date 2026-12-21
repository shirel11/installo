using System.Runtime.InteropServices;
using Installo.Core.Diagnostics;
using Installo.Core.Msi;

namespace Installo.Core.Validation;

/// <summary>
/// Runs Microsoft's ICE validation (darice.cub) against a built MSI, the same way Orca and msival2 do:
/// the cube is merged into a temp copy of the package, the copy is opened for evaluation only
/// (nothing is installed) and the <c>_ICESequence</c> table is run while ICE messages are captured.
/// </summary>
/// <remarks>
/// The external UI handler of Windows Installer is process-wide, so calls are serialized with a static lock.
/// Concurrent callers wait for each other; other code in the same process that sets its own external UI
/// handler must not run at the same time.
/// </remarks>
public static unsafe class IceValidator
{
    private static readonly object Gate = new();
    private static List<List<string>>? s_captured;

    /// <summary>
    /// ICE91 warns once per file that is installed to a per-user folder (for example LocalAppData), because such a file
    /// would be shared by users in a per-machine package. For <c>scope: perUser</c> that is exactly the intended layout,
    /// so the warnings are replaced by one informational line with the count. Other scopes are returned unchanged.
    /// </summary>
    /// <param name="diagnostics">ICE results.</param>
    /// <param name="perUser">True when the project scope is perUser.</param>
    public static IReadOnlyList<Diagnostic> CollapsePerUserIce91(IReadOnlyList<Diagnostic> diagnostics, bool perUser)
    {
        if (!perUser)
        {
            return diagnostics;
        }

        var ice91 = diagnostics.Where(d => d.Code.Equals("ICE91", StringComparison.OrdinalIgnoreCase)).ToList();
        if (ice91.Count == 0)
        {
            return diagnostics;
        }

        var result = diagnostics.Where(d => !ice91.Contains(d)).ToList();
        result.Add(new Diagnostic("ICE91", Severity.Info,
            $"{ice91.Count} file(s) are installed to per-user folders. This is expected for a per-user package (ICE91 is shown once instead of per file)."));
        return result;
    }

    /// <summary>Validates <paramref name="msiPath"/> and returns ICE errors and warnings as diagnostics.</summary>
    /// <param name="msiPath">The package to validate. It is not modified (a temp copy is used).</param>
    /// <param name="cubPath">Path to darice.cub, or null to locate it automatically.</param>
    public static IReadOnlyList<Diagnostic> Validate(string msiPath, string? cubPath = null) =>
        Validate(msiPath, cubPath, includeInfo: false, suppress: null);

    /// <summary>Validates <paramref name="msiPath"/>, optionally including informational ICE messages.</summary>
    /// <param name="msiPath">The package to validate. It is not modified.</param>
    /// <param name="cubPath">Path to darice.cub, or null to locate it automatically.</param>
    /// <param name="includeInfo">True to also return type 3 (info) messages as <see cref="Severity.Info"/>.</param>
    public static IReadOnlyList<Diagnostic> Validate(string msiPath, string? cubPath, bool includeInfo) =>
        Validate(msiPath, cubPath, includeInfo, suppress: null);

    /// <summary>
    /// Validates a merge module with mergemod.cub (located like darice.cub). The engine can only open a package that has a ProductCode,
    /// which the cube brings in its own Property table: the messages about that table, and about the scratch columns the ICEs add
    /// (_ICEM07CAB and the like), describe the validation itself, not the module, and are dropped.
    /// </summary>
    /// <param name="msmPath">The merge module. It is not modified.</param>
    /// <exception cref="FileNotFoundException">mergemod.cub was not found.</exception>
    public static IReadOnlyList<Diagnostic> ValidateMergeModule(string msmPath)
    {
        bool ownProperties;
        using (var db = MsiDatabase.OpenReadOnly(msmPath))
        {
            ownProperties = db.TableExists("Property");
        }

        return Validate(msmPath, IceCubLocator.LocateMergeModule()).Where(d =>
            !(d.Code == "ICE03" && (d.Message.Contains("Column: _ICE", StringComparison.OrdinalIgnoreCase) || (!ownProperties && d.Message.StartsWith("Table: Property ", StringComparison.Ordinal))))
            && !(d.Code == "ICEM10" && d.Message.Contains("'ProductCode'", StringComparison.Ordinal))).ToList();
    }

    /// <summary>Validates <paramref name="msiPath"/>, dropping messages of the suppressed ICEs.</summary>
    /// <param name="msiPath">The package to validate. It is not modified.</param>
    /// <param name="cubPath">Path to darice.cub, or null to locate it automatically.</param>
    /// <param name="includeInfo">True to also return info messages.</param>
    /// <param name="suppress">ICE names to drop (for example <c>ICE03</c>), compared case-insensitively. May be null.</param>
    public static IReadOnlyList<Diagnostic> Validate(
        string msiPath, string? cubPath, bool includeInfo, IEnumerable<string>? suppress)
    {
        ArgumentException.ThrowIfNullOrEmpty(msiPath);
        if (!File.Exists(msiPath))
        {
            throw new FileNotFoundException("MSI file not found.", msiPath);
        }

        string cub = cubPath ?? IceCubLocator.Locate();
        if (!File.Exists(cub))
        {
            throw new FileNotFoundException("ICE cube file not found.", cub);
        }

        var suppressed = new HashSet<string>(suppress ?? [], StringComparer.OrdinalIgnoreCase);
        string work = Path.Combine(Path.GetTempPath(), "installo-ice-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string copy = Path.Combine(work, "package.msi");
            File.Copy(msiPath, copy);
            File.SetAttributes(copy, FileAttributes.Normal);
            MergeCube(copy, cub);

            List<List<string>> messages;
            lock (Gate)
            {
                messages = RunSequence(copy);
            }

            var result = new List<Diagnostic>();
            foreach (List<string> fields in messages)
            {
                Diagnostic? d = IceMessageParser.Parse(fields);
                if (d is null || suppressed.Contains(d.Code) || (d.Severity == Severity.Info && !includeInfo))
                {
                    continue;
                }

                result.Add(d);
            }

            return result;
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
    }

    private static void MergeCube(string packagePath, string cubPath)
    {
        Check(IceNative.MsiOpenDatabase(packagePath, IceNative.DbOpenTransact, out uint db), "MsiOpenDatabase(package)");
        try
        {
            // The cube is opened read-only straight from its (possibly read-only) location.
            Check(IceNative.MsiOpenDatabase(cubPath, IceNative.DbOpenReadOnly, out uint cub), "MsiOpenDatabase(cube)");
            try
            {
                // Conflicting rows (for example _Validation) keep the package version; the failure is expected and harmless.
                uint rc = IceNative.MsiDatabaseMerge(db, cub, "MergeErrors");
                if (rc != 0 && rc != IceNative.ErrorFunctionFailed)
                {
                    throw MsiException.Create(rc, "MsiDatabaseMerge");
                }
            }
            finally
            {
                IceNative.MsiCloseHandle(cub);
            }

            Check(IceNative.MsiDatabaseCommit(db), "MsiDatabaseCommit");
        }
        finally
        {
            IceNative.MsiCloseHandle(db);
        }

        // The merge error table is our own artifact; left in place it would trigger ICE03 on itself.
        using var package = MsiDatabase.OpenTransact(packagePath);
        if (package.TableExists("MergeErrors"))
        {
            package.Execute("DROP TABLE `MergeErrors`");
        }

        // The engine looks the ProductCode up on this machine when it opens the package: with another build of the
        // same product installed it refuses with 1638. The temp copy gets a throwaway code so validation never
        // depends on what is installed. No ICE compares the ProductCode to anything but the GUID format.
        if (package.TableExists("Property"))
        {
            package.Execute(
                $"UPDATE `Property` SET `Value` = '{Guid.NewGuid().ToString("B").ToUpperInvariant()}' WHERE `Property` = 'ProductCode'");
        }

        package.Commit();
    }

    private static List<List<string>> RunSequence(string packagePath)
    {
        var captured = new List<List<string>>();
        s_captured = captured;
        delegate* unmanaged[Stdcall]<nint, uint, uint, int> previous = null;
        uint previousUi = IceNative.MsiSetInternalUI(IceNative.InstallUiLevelNone, null);
        IceNative.MsiSetExternalUIRecord(&OnMessage, IceNative.FilterMask, 0, &previous);
        try
        {
            // 1618: another install (often Windows Update) holds the installer mutex; wait up to two minutes for it.
            uint package = 0;
            uint openRc = IceNative.MsiOpenPackageEx(packagePath, IceNative.OpenPackageNormal, out package);
            for (int attempt = 0; openRc == 1618 && attempt < 60; attempt++)
            {
                Thread.Sleep(2000);
                openRc = IceNative.MsiOpenPackageEx(packagePath, IceNative.OpenPackageNormal, out package);
            }

            Check(openRc, "MsiOpenPackageEx");
            try
            {
                // Flag 0 on purpose: with MSIOPENPACKAGEFLAGS_IGNOREMACHINESTATE the engine is "restricted" and refuses the
                // ICE custom actions. Opening for evaluation and running only _ICESequence installs nothing.
                // 1603 (fatal) or 1602 (user cancel) can follow an ICE that aborts; messages seen so far are still valid.
                uint rc = IceNative.MsiSequence(package, "_ICESequence", 0);
                if (rc != 0 && captured.Count == 0)
                {
                    throw MsiException.Create(rc, "MsiSequence(_ICESequence)");
                }
            }
            finally
            {
                IceNative.MsiCloseHandle(package);
            }
        }
        finally
        {
            IceNative.MsiSetExternalUIRecord(previous, previous == null ? 0u : IceNative.FilterMask, 0, null);
            IceNative.MsiSetInternalUI(previousUi, null);
            s_captured = null;
        }

        return captured;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static int OnMessage(nint context, uint messageType, uint record)
    {
        try
        {
            uint kind = messageType >> 24;
            if (kind is not (IceNative.MessageUser or IceNative.MessageInfo or IceNative.MessageWarning or IceNative.MessageError)
                || s_captured is null || record == 0)
            {
                return 0;
            }

            // ICEs send the whole message in field 0 as tab separated text; [n] markers refer to the other fields.
            string? template = IceNative.GetString(record, 0);
            List<string>? fields = null;
            if (template is not null && template.StartsWith("ICE", StringComparison.OrdinalIgnoreCase))
            {
                fields = [.. (IceNative.Format(record) ?? template).Split('\t')];
            }
            else
            {
                // Fallback: the message delivered as separate record fields.
                var list = new List<string>();
                uint count = IceNative.MsiRecordGetFieldCount(record);
                for (uint i = 1; i <= count; i++)
                {
                    list.Add(IceNative.GetString(record, i) ?? string.Empty);
                }

                if (list.Count >= 3 && list[0].StartsWith("ICE", StringComparison.OrdinalIgnoreCase))
                {
                    fields = list;
                }
            }

            if (fields is not null)
            {
                s_captured.Add(fields);
            }

            return 1;
        }
        catch
        {
            return 0;
        }
    }

    private static void Check(uint rc, string operation) => MsiException.ThrowIfFailed(rc, operation);
}
