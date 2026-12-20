using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Msi;

namespace Installo.Core.Bundle;

// bundle.chain: manifest entries and payloads of the chained packages, and the Apps & Features registration of the bundle.
public static partial class BundleBuilder
{
    private static readonly long[] ChainSuccess = [0, 3010, 1641];
    private static readonly long[] ChainReboot = [3010, 1641];

    /// <summary>The bundle UpgradeCode: <c>bundle.upgradeCode</c>, else derived from the product UpgradeCode (stable across versions).</summary>
    public static Guid BundleUpgradeCode(InstalloProject project) =>
        project.Bundle.UpgradeCode ?? DeterministicGuid.Create(project.Product.UpgradeCode, "installo-bundle");

    /// <summary>The Apps &amp; Features key name of one bundle version.</summary>
    public static Guid BundleId(InstalloProject project) =>
        DeterministicGuid.Create(BundleUpgradeCode(project), project.Product.Version.ToString());

    private static bool TryBuildChain(InstalloProject project, string msiPath, string msiPayload, BundleOptions options, string work, IPayloadDownloader downloader,
        List<Diagnostic> diagnostics, List<(string Name, string Path)> payloadFiles, out List<BundlePackage> chain, out BundleRegistration registration)
    {
        chain = [];
        var version = project.Product.Version.ToString();
        registration = new BundleRegistration(DeterministicGuid.ToMsiString(BundleId(project)), DeterministicGuid.ToMsiString(BundleUpgradeCode(project)),
            version, project.Product.Name, project.Product.Manufacturer, project.Scope == InstallScope.PerUser);
        bool Error(string code, string message)
        {
            diagnostics.Add(new Diagnostic(code, Severity.Error, message));
            return false;
        }

        if (!TryReadMsiCodes(msiPath, out var productCode, out var productUpgrade, out var why))
        {
            return Error(BundleCodes.ChainPackageUnreadable, $"The ProductCode of the main MSI '{msiPath}' cannot be read: {why}");
        }

        foreach (var spec in project.Bundle.Chain)
        {
            if (spec.IsProduct)
            {
                var info = new FileInfo(msiPath);
                chain.Add(new BundlePackage(ChainPackageSpec.ProductId, project.Product.Name, "product", msiPayload, Sanitize(info.Name), info.Length,
                    HashFile(msiPath), "", "", "", "", [], productCode, null, [], true, false, null, ChainSuccess, ChainReboot,
                    new DetectionSpec("all", [new DetectionRule("msiProduct", ProductCode: productCode)])));
                continue;
            }

            // The file is needed here when it is embedded, and for msi/msp also online (to read its codes); a download is verified by its pin.
            string? local = null, payload = null, sha = spec.Sha256;
            var fileName = Sanitize(spec.Source is not null ? Path.GetFileName(spec.Source) : FileNameOf(spec));
            if (spec.Source is not null)
            {
                local = Path.GetFullPath(spec.Source, project.ProjectDirectory);
                if (!File.Exists(local))
                {
                    return Error(BundleCodes.ChainSourceMissing, $"The source file '{spec.Source}' of the chain package '{spec.Name}' was not found (looked at '{local}').");
                }
            }
            else if (options.Offline || spec.Type != "exe")
            {
                local = Path.Combine(work, "chain-" + spec.Id + "-" + fileName);
                try
                {
                    downloader.Download(new Uri(spec.Url!), local);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    return Error(BundleCodes.DownloadFailed, $"Downloading '{spec.Name}' from {spec.Url} failed: {ex.Message}");
                }

                var actual = HashFile(local);
                if (!string.Equals(actual, spec.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    return Error(BundleCodes.HashMismatch, $"The download of '{spec.Name}' has SHA-256 {actual}, but 'sha256' says {spec.Sha256}.");
                }
            }

            long size = 0;
            if (local is not null && (spec.Source is not null || options.Offline))
            {
                payload = $"chain/{spec.Id}/{fileName}";
                sha = HashFile(local);
                size = new FileInfo(local).Length;
                payloadFiles.Add((payload, local));
            }

            string? code = null, patch = null;
            List<string> targets = [];
            var rules = spec.Detect.ToList();
            if (spec.Type == "msi")
            {
                if (!TryReadMsiCodes(local!, out var c, out var upgrade, out why))
                {
                    return Error(BundleCodes.ChainPackageUnreadable, $"The ProductCode of the chain package '{spec.Name}' cannot be read: {why}");
                }

                code = c;
                if (upgrade is not null && string.Equals(upgrade, productUpgrade, StringComparison.OrdinalIgnoreCase))
                {
                    diagnostics.Add(new Diagnostic(BundleCodes.ChainSharesUpgradeCode, Severity.Warning,
                        $"The chain package '{spec.Name}' has the UpgradeCode of the main product ({upgrade}), so installing one removes the other."));
                }

                if (rules.Count == 0)
                {
                    rules.Add(new DetectionRule("msiProduct", ProductCode: code));
                }
            }
            else if (spec.Type == "msp")
            {
                if (!TryReadPatchCodes(local!, out patch, out targets, out why))
                {
                    return Error(BundleCodes.ChainPackageUnreadable, $"The patch code of the chain package '{spec.Name}' cannot be read: {why}");
                }

                if (rules.Count == 0 && targets.Count == 0)
                {
                    diagnostics.Add(new Diagnostic(BundleCodes.ChainPatchWithoutTarget, Severity.Warning,
                        $"The patch '{spec.Name}' names no target ProductCode and has no 'detect' rules, so setup.exe applies it on every run."));
                }
            }
            else
            {
                if (rules.Count == 0)
                {
                    diagnostics.Add(new Diagnostic(BundleCodes.ChainExeWithoutDetect, Severity.Warning,
                        $"The chain package '{spec.Name}' has no 'detect' rules, so setup.exe cannot tell whether it is installed: it runs on every install and is never removed."));
                }

                if (string.IsNullOrWhiteSpace(spec.UninstallArguments))
                {
                    diagnostics.Add(new Diagnostic(BundleCodes.ChainExeWithoutUninstall, Severity.Warning,
                        $"The chain package '{spec.Name}' has no 'uninstallArguments', so a rollback or an uninstall of the bundle leaves it installed."));
                }
            }

            var success = (spec.SuccessCodes.Count > 0 ? spec.SuccessCodes : ChainSuccess).ToList();
            var reboot = (spec.RebootCodes.Count > 0 ? spec.RebootCodes : ChainReboot.Where(success.Contains)).ToList();
            success.AddRange(reboot.Where(c => !success.Contains(c)));
            var when = spec.When is null ? null : new BundleCondition(spec.When.Arch, spec.When.MinOsBuild ?? 0, spec.When.Property);
            chain.Add(new BundlePackage(spec.Id, spec.Name, spec.Type, payload, fileName, size, sha, payload is null ? spec.Url ?? "" : "",
                spec.Arguments ?? "", spec.UninstallArguments ?? "", spec.RepairArguments ?? "",
                spec.Properties.Select(p => new BundleProperty(p.Key, p.Value)).ToList(), code, patch, targets, spec.Vital, spec.Visible, when,
                success, reboot, new DetectionSpec(spec.DetectAny ? "any" : "all", rules)));
        }

        return true;
    }

    private static string FileNameOf(ChainPackageSpec spec)
    {
        var leaf = Path.GetFileName(new Uri(spec.Url!).AbsolutePath);
        return leaf.EndsWith("." + spec.Type, StringComparison.OrdinalIgnoreCase) ? leaf : spec.Id + "." + spec.Type;
    }

    /// <summary>Reads ProductCode and UpgradeCode from the Property table of an MSI.</summary>
    internal static bool TryReadMsiCodes(string path, out string productCode, out string? upgradeCode, out string why)
    {
        productCode = "";
        upgradeCode = null;
        why = "";
        try
        {
            using var db = MsiDatabase.OpenReadOnly(path);
            foreach (var row in db.ReadRows("Property", "Property", "Value"))
            {
                if (row[0] == "ProductCode" && Guid.TryParse(row[1], out var p))
                {
                    productCode = DeterministicGuid.ToMsiString(p);
                }
                else if (row[0] == "UpgradeCode" && Guid.TryParse(row[1], out var u))
                {
                    upgradeCode = DeterministicGuid.ToMsiString(u);
                }
            }
        }
        catch (MsiException ex)
        {
            why = ex.Message;
            return false;
        }

        why = "it has no ProductCode property.";
        return productCode.Length > 0;
    }

    /// <summary>Reads the patch code (summary Revision Number) and the target ProductCodes (summary Template) of an MSP.</summary>
    internal static bool TryReadPatchCodes(string path, out string? patchCode, out List<string> targets, out string why)
    {
        patchCode = null;
        targets = [];
        why = "";
        try
        {
            using var db = MsiDatabase.OpenPatchReadOnly(path);
            var summary = db.SummaryInfo;
            var revision = summary.RevisionNumber ?? "";
            if (revision.Length >= 38 && Guid.TryParse(revision[..38], out var g))
            {
                patchCode = DeterministicGuid.ToMsiString(g);
            }

            foreach (var part in (summary.Template ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (Guid.TryParse(part, out var t))
                {
                    targets.Add(DeterministicGuid.ToMsiString(t));
                }
            }
        }
        catch (MsiException ex)
        {
            why = ex.Message;
            return false;
        }

        why = "the summary Revision Number does not start with a patch code GUID.";
        return patchCode is not null;
    }
}
