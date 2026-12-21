using System.Globalization;
using System.Runtime.InteropServices;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Msi;

namespace Installo.Core.Patching;

/// <summary>What patch to create.</summary>
/// <param name="BaselineMsi">The released MSI that is installed on the machines to update.</param>
/// <param name="TargetMsi">The new build that contains the update.</param>
/// <param name="OutputMsp">Where to write the patch.</param>
public sealed record PatchRequest(string BaselineMsi, string TargetMsi, string OutputMsp)
{
    /// <summary>Patch title shown in Programs and Features. Default: "Update to &lt;ProductName&gt; &lt;version&gt;".</summary>
    public string? DisplayName { get; init; }

    /// <summary>Patch description. Default: the display name.</summary>
    public string? Description { get; init; }

    /// <summary>Link shown for the patch in Programs and Features. Default: about:blank.</summary>
    public string? MoreInfoUrl { get; init; }

    /// <summary>Patch classification: Update, Hotfix, Security Update, Critical Update, Service Pack or Update Rollup.</summary>
    public string Classification { get; init; } = "Update";

    /// <summary>True to rewrite the target ProductCode to the baseline one in a temporary copy (see <see cref="PatchGuard"/>).</summary>
    public bool AlignProductCode { get; init; }

    /// <summary>True when users can uninstall the patch (default).</summary>
    public bool AllowRemoval { get; init; } = true;

    /// <summary>Full path of PatchWiz.dll; null to locate it.</summary>
    public string? PatchWizPath { get; init; }

    /// <summary>More released MSIs the same patch updates (extra target images), besides <see cref="BaselineMsi"/>.</summary>
    public IReadOnlyList<string> AdditionalBaselines { get; init; } = [];

    /// <summary>Patch family (PatchSequence.PatchFamily): patches of one family sequence and supersede each other.</summary>
    public string Family { get; init; } = "InstalloPatch";

    /// <summary>Order of the patch in its family (a version); null uses the target ProductVersion.</summary>
    public string? Sequence { get; init; }

    /// <summary>True when the patch supersedes the earlier patches of its family (cumulative).</summary>
    public bool Supersede { get; init; } = true;

    /// <summary>Every baseline: <see cref="BaselineMsi"/> first, then <see cref="AdditionalBaselines"/>.</summary>
    public IReadOnlyList<string> Baselines => [BaselineMsi, .. AdditionalBaselines];
}

/// <summary>Result of <see cref="PatchBuilder.Create"/>.</summary>
/// <param name="Diagnostics">Everything found; the patch exists when none is an error.</param>
/// <param name="OutputPath">The patch, or null when it was not created.</param>
public sealed record PatchResult(IReadOnlyList<Diagnostic> Diagnostics, string? OutputPath)
{
    /// <summary>True when the patch was written.</summary>
    public bool Success => OutputPath is not null && Diagnostics.All(d => d.Severity != Severity.Error);
}

/// <summary>
/// Creates a patch (.msp) with PatchWiz (<c>UiCreatePatchPackageEx</c>) from a generated PCP database.
/// The PCP is a plain MSI database, so it is written with the same msi.dll wrapper as everything else.
/// </summary>
public static unsafe class PatchBuilder
{
    private const string FamilyName = "Installo";

    /// <summary>Runs the patch checks and then creates the patch.</summary>
    public static PatchResult Create(PatchRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        foreach (string file in request.Baselines.Append(request.TargetMsi))
        {
            if (!File.Exists(file))
            {
                return Fail(PatchCodes.Unreadable, $"The MSI was not found: {file}");
            }
        }

        var found = new List<Diagnostic>(request.Baselines.SelectMany(b => PatchGuard.Check(b, request.TargetMsi, request.AlignProductCode)));
        if (found.Any(d => d.Severity == Severity.Error))
        {
            return new PatchResult(found, null);
        }

        string? dll = request.PatchWizPath ?? PatchWizLocator.TryLocate();
        if (dll is null || !File.Exists(dll))
        {
            found.Add(new Diagnostic(PatchCodes.PatchWizMissing, Severity.Error, PatchWizLocator.MissingMessage));
            return new PatchResult(found, null);
        }

        string work = Path.Combine(Path.GetTempPath(), "installo-msp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var baselines = request.Baselines.Select((b, i) => Stage(b, Path.Combine(work, "baseline" + i))).ToList();
            string target = Stage(request.TargetMsi, Path.Combine(work, "target"));
            string targetName, targetVersion;
            var baselineCodes = new List<string>();
            foreach (string staged0 in baselines)
            {
                using MsiDatabase db = MsiDatabase.OpenReadOnly(staged0);
                baselineCodes.Add(Prop(db, "ProductCode"));
            }

            string baselineCode = baselineCodes[0];
            if (request.AlignProductCode && baselineCodes.Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
            {
                found.Add(new Diagnostic(PatchCodes.BaselinesDiffer, Severity.Error,
                    $"alignProductCode rewrites the target ProductCode to one baseline, but the baselines have different ProductCodes ({string.Join(", ", baselineCodes.Distinct(StringComparer.OrdinalIgnoreCase))}). Build one patch per ProductCode, or keep the ProductCode fixed (product.productCode)."));
                return new PatchResult(found, null);
            }

            if (request.AlignProductCode)
            {
                using MsiDatabase db = MsiDatabase.OpenTransact(target);
                if (!Prop(db, "ProductCode").Equals(baselineCode, StringComparison.OrdinalIgnoreCase))
                {
                    db.Execute("UPDATE `Property` SET `Value` = ? WHERE `Property` = ?", baselineCode, "ProductCode");
                    db.Commit();
                    found.Add(new Diagnostic(PatchCodes.ProductCodeAligned, Severity.Info,
                        $"The target ProductCode was set to the baseline ProductCode {baselineCode} (in a temporary copy) so the patch can target the installed product."));
                }
            }

            using (MsiDatabase db = MsiDatabase.OpenReadOnly(target))
            {
                targetName = Prop(db, "ProductName");
                targetVersion = Prop(db, "ProductVersion");
            }

            string output = Path.GetFullPath(request.OutputMsp);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            string staged = Path.Combine(work, "patch.msp");
            string pcp = Path.Combine(work, "patch.pcp");
            // PatchWiz needs uncompressed images, which is what an administrative install produces.
            string targetImage = Path.Combine(work, "image-target");
            var images = baselines.Select((b, i) => (Msi: b, Dir: Path.Combine(work, "image-baseline" + i))).Append((Msi: target, Dir: targetImage)).ToList();
            foreach ((string msi, string dir) in images)
            {
                Directory.CreateDirectory(dir);
                uint admin = PatchValidator.AdminInstall(msi, dir);
                if (admin != 0)
                {
                    found.Add(new Diagnostic(PatchCodes.PatchWizFailed, Severity.Error,
                        $"{Path.GetFileName(msi)} could not be extracted to an administrative image (error {admin}). PatchWiz needs the uncompressed files."));
                    return new PatchResult(found, null);
                }
            }

            var baselineImages = images.Take(baselines.Count).Select(x => Path.Combine(x.Dir, Path.GetFileName(x.Msi))).ToList();
            WritePcp(request, pcp, baselineImages, Path.Combine(targetImage, Path.GetFileName(target)), staged, baselineCodes, targetName, targetVersion);

            string log = Path.Combine(work, "patchwiz.log");
            uint rc = Invoke(dll, pcp, staged, log, Path.Combine(work, "pwtemp"));
            if (rc != 0 || !File.Exists(staged))
            {
                found.Add(new Diagnostic(PatchCodes.PatchWizFailed, Severity.Error,
                    $"PatchWiz failed with error {rc}{Describe(rc)}. {TailOf(log)}"));
                return new PatchResult(found, null);
            }

            File.Copy(staged, output, true);
            return new PatchResult(found, output);
        }
        catch (Exception ex) when (ex is MsiException or IOException or BadImageFormatException or DllNotFoundException)
        {
            found.Add(new Diagnostic(PatchCodes.PatchWizFailed, Severity.Error, "Creating the patch failed: " + ex.Message));
            return new PatchResult(found, null);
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

    private static PatchResult Fail(string code, string message) =>
        new([new Diagnostic(code, Severity.Error, message)], null);

    private static string TailOf(string log)
    {
        try
        {
            string text = File.ReadAllText(log).Replace("\0", "").Trim();
            return text.Length == 0 ? "PatchWiz wrote no log." : "PatchWiz log: " + (text.Length > 1500 ? text[^1500..] : text);
        }
        catch (IOException)
        {
            return "";
        }
    }

    private static string Describe(uint rc) => rc switch
    {
        0xC00E5115 => " (ERROR_PCW_UPGRADED_IMAGE_COMPRESSED)",
        0xC00E5113 => " (ERROR_PCW_UPGRADED_IMAGE_PATH_NOT_EXIST)",
        0xC00E5120 => " (missing source files in the upgraded image)",
        0xC00E5121 => " (missing source files in the target image)",
        0xC00E517C => " (ERROR_PCW_MATCHED_PRODUCT_VERSIONS)",
        2 => " (file not found)",
        87 => " (invalid parameter: the PCP database was rejected)",
        1627 => " (function failed)",
        _ => "",
    };

    private static string Prop(MsiDatabase db, string name)
    {
        foreach (MsiRecord r in db.Query("SELECT `Value` FROM `Property` WHERE `Property` = ?", name))
        {
            using (r)
            {
                return r.GetString(1) ?? "";
            }
        }

        return "";
    }

    /// <summary>Copies an MSI (and next to it any external cabinet) into its own folder so PatchWiz works on private copies.</summary>
    private static string Stage(string msi, string folder)
    {
        Directory.CreateDirectory(folder);
        string source = Path.GetFullPath(msi);
        foreach (string file in Directory.EnumerateFiles(Path.GetDirectoryName(source)!, "*.cab"))
        {
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)), true);
        }

        string copy = Path.Combine(folder, Path.GetFileName(source));
        File.Copy(source, copy, true);
        File.SetAttributes(copy, FileAttributes.Normal);
        return copy;
    }

    private static uint Invoke(string dll, string pcp, string patch, string logPath, string tempFolder)
    {
        Directory.CreateDirectory(tempFolder);
        nint library = NativeLibrary.Load(dll);
        try
        {
            fixed (char* pPcp = pcp)
            fixed (char* pPatch = patch)
            fixed (char* pLog = logPath)
            fixed (char* pTemp = tempFolder)
            {
                if (NativeLibrary.TryGetExport(library, "UiCreatePatchPackageExW", out nint ex))
                {
                    // (pcp, patch, log path, status window, temp folder, remove temp contents, flags (0 = no UI), reserved)
                    return ((delegate* unmanaged[Stdcall]<char*, char*, char*, nint, char*, int, uint, uint, uint>)ex)(pPcp, pPatch, pLog, 0, pTemp, 1, 0, 0);
                }

                nint plain = NativeLibrary.GetExport(library, "UiCreatePatchPackageW");
                return ((delegate* unmanaged[Stdcall]<char*, char*, char*, nint, char*, uint>)plain)(pPcp, pPatch, pLog, 0, pTemp);
            }
        }
        finally
        {
            NativeLibrary.Free(library);
        }
    }
    /// <summary>Writes the PCP database from the documented PatchWiz schema.</summary>
    private static void WritePcp(
        PatchRequest request, string pcp, IReadOnlyList<string> baselines, string target, string output, IReadOnlyList<string> baselineCodes, string productName, string version)
    {
        int highestSequence = baselines.Append(target).Max(HighestSequence);
        string baselineCode = string.Join(";", baselineCodes.Distinct(StringComparer.OrdinalIgnoreCase));
        string upgradeCode = "", manufacturer = "";
        using (MsiDatabase db = MsiDatabase.OpenReadOnly(target))
        {
            upgradeCode = Prop(db, "UpgradeCode");
            manufacturer = Prop(db, "Manufacturer");
        }

        string patchGuid = Guid.TryParse(upgradeCode, out Guid ns)
            ? DeterministicGuid.CreateMsiString(ns, $"patch|{baselineCode}|{string.Join("|", baselines.Select(HashOf))}|{HashOf(target)}|{request.Family}|{request.Sequence}")
            : "{" + Guid.NewGuid().ToString().ToUpperInvariant() + "}";
        string display = request.DisplayName ?? $"Update to {productName} {version}";

        using MsiDatabase db2 = MsiDatabase.Create(pcp);
        db2.SetCodepage(1252);
        db2.Execute("CREATE TABLE `Properties` (`Name` CHAR(72) NOT NULL, `Value` LONGCHAR PRIMARY KEY `Name`)");
        db2.Execute("CREATE TABLE `ImageFamilies` (`Family` CHAR(8) NOT NULL, `MediaSrcPropName` CHAR(72), `MediaDiskId` SHORT, `FileSequenceStart` LONG, `DiskPrompt` CHAR(128), `VolumeLabel` CHAR(32) PRIMARY KEY `Family`)");
        db2.Execute("CREATE TABLE `UpgradedImages` (`Upgraded` CHAR(13) NOT NULL, `MsiPath` CHAR(255) NOT NULL, `PatchMsiPath` CHAR(255), `SymbolPaths` CHAR(255), `Family` CHAR(8) NOT NULL PRIMARY KEY `Upgraded`)");
        db2.Execute("CREATE TABLE `UpgradedFilesToIgnore` (`Upgraded` CHAR(13) NOT NULL, `FTK` CHAR(72) NOT NULL PRIMARY KEY `Upgraded`, `FTK`)");
        db2.Execute("CREATE TABLE `TargetImages` (`Target` CHAR(13) NOT NULL, `MsiPath` CHAR(255) NOT NULL, `SymbolPaths` CHAR(255), `Upgraded` CHAR(13) NOT NULL, `Order` SHORT NOT NULL, `ProductValidateFlags` CHAR(16), `IgnoreMissingSrcFiles` SHORT NOT NULL PRIMARY KEY `Target`)");
        db2.Execute("CREATE TABLE `TargetFiles_OptionalData` (`Target` CHAR(13) NOT NULL, `FTK` CHAR(72) NOT NULL, `SymbolPaths` CHAR(255), `IgnoreOffsets` CHAR(255), `IgnoreLengths` CHAR(255), `RetainOffsets` CHAR(255) PRIMARY KEY `Target`, `FTK`)");
        db2.Execute("CREATE TABLE `FamilyFileRanges` (`Family` CHAR(8) NOT NULL, `FTK` CHAR(72) NOT NULL, `RetainOffsets` CHAR(255) NOT NULL, `RetainLengths` CHAR(255) NOT NULL PRIMARY KEY `Family`, `FTK`)");
        db2.Execute("CREATE TABLE `ExternalFiles` (`Family` CHAR(8) NOT NULL, `FTK` CHAR(72) NOT NULL, `FilePath` CHAR(255) NOT NULL, `SymbolPaths` CHAR(255), `IgnoreOffsets` CHAR(255), `IgnoreLengths` CHAR(255), `RetainOffsets` CHAR(255), `Order` SHORT NOT NULL PRIMARY KEY `Family`, `FTK`, `FilePath`)");
        db2.Execute("CREATE TABLE `PatchSequence` (`PatchFamily` CHAR(72) NOT NULL, `Target` CHAR(255), `Sequence` CHAR(72), `Supersede` SHORT PRIMARY KEY `PatchFamily`, `Target`)");

        var properties = new (string Name, string Value)[]
        {
            ("PatchOutputPath", output),
            ("PatchGUID", patchGuid),
            ("PatchSourceList", FamilyName + "Source"),
            ("ListOfTargetProductCodes", baselineCode),
            ("MinimumRequiredMsiVersion", "300"),
            ("IncludeWholeFilesOnly", "0"),
            ("OptimizePatchSizeForLargeFiles", "0"),
        };
        foreach ((string name, string value) in properties)
        {
            db2.Execute("INSERT INTO `Properties` (`Name`, `Value`) VALUES (?, ?)", name, value);
        }

        db2.Execute("CREATE TABLE `PatchMetadata` (`Company` CHAR(72), `Property` CHAR(72) NOT NULL, `Value` CHAR(72) PRIMARY KEY `Company`, `Property`)");
        var metadata = new (string Name, string Value)[]
        {
            ("AllowRemoval", request.AllowRemoval ? "1" : "0"),
            ("Classification", request.Classification),
            ("DisplayName", display),
            ("Description", request.Description ?? display),
            ("ManufacturerName", manufacturer),
            ("MoreInfoURL", request.MoreInfoUrl ?? "about:blank"),
            ("TargetProductName", productName),
        };
        foreach ((string name, string value) in metadata)
        {
            db2.Execute("INSERT INTO `PatchMetadata` (`Company`, `Property`, `Value`) VALUES (?, ?, ?)", null, name, value);
        }

        // Sequencing: one family per product, ordered by the target version. Supersede 1 makes the patch cumulative.
        string sequence = request.Sequence is { } given && Version.TryParse(given, out Version? fixedSequence)
            ? $"{fixedSequence.Major}.{fixedSequence.Minor}.{Math.Max(0, fixedSequence.Build)}.{Math.Max(0, fixedSequence.Revision)}"
            : MsiVersion.TryParse(version, out MsiVersion parsed, out _) ? $"{parsed.Major}.{parsed.Minor}.{parsed.Build}.{parsed.Revision ?? 0}" : "1.0.0.0";
        db2.Execute("INSERT INTO `PatchSequence` (`PatchFamily`, `Target`, `Sequence`, `Supersede`) VALUES (?, ?, ?, ?)", request.Family, null, sequence, request.Supersede ? 1 : 0);
        db2.Execute("INSERT INTO `ImageFamilies` (`Family`, `MediaSrcPropName`, `MediaDiskId`, `FileSequenceStart`) VALUES (?, ?, ?, ?)",
            FamilyName, FamilyName + "Source", 2, highestSequence + 1);
        db2.Execute("INSERT INTO `UpgradedImages` (`Upgraded`, `MsiPath`, `Family`) VALUES (?, ?, ?)", "Upgraded", target, FamilyName);
        for (int i = 0; i < baselines.Count; i++)
        {
            db2.Execute("INSERT INTO `TargetImages` (`Target`, `MsiPath`, `Upgraded`, `Order`, `ProductValidateFlags`, `IgnoreMissingSrcFiles`) VALUES (?, ?, ?, ?, ?, ?)",
                "Target" + (i + 1).ToString(CultureInfo.InvariantCulture), baselines[i], "Upgraded", i + 1, "0x00000922", 0);
        }
        db2.Commit();
    }

    private static int HighestSequence(string msi)
    {
        int highest = 0;
        using MsiDatabase db = MsiDatabase.OpenReadOnly(msi);
        foreach (MsiRecord r in db.Query("SELECT `Sequence` FROM `File`"))
        {
            using (r)
            {
                if (int.TryParse(r.GetString(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
                {
                    highest = Math.Max(highest, n);
                }
            }
        }

        return highest;
    }

    private static string HashOf(string path) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)))[..16];
}
