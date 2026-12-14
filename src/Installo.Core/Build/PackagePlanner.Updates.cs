using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Updates;

namespace Installo.Core.Build;

/// <summary>Built-in updates (<c>updates:</c>): the updater and its configuration are installed in the <c>Updater</c> folder of the product.</summary>
/// <remarks>
/// The updater files are copied from the folder found by <see cref="UpdaterLocator"/> to a scratch folder, next to a generated
/// <c>installo-updater.json</c> (feed address, channel, installed version, upgrade code, the PEM text of the public key and whether the MSI must be
/// Authenticode-signed). Then they join the file list like any other file, so they follow the install state of the first feature and are removed on uninstall.
/// Only the public key is stored; the private key never touches the build.
/// </remarks>
internal sealed partial class PackagePlanner
{
    /// <summary>Folder with the built updater; null searches with <see cref="UpdaterLocator"/>.</summary>
    public string? UpdaterDirectory { get; init; }

    private void AddUpdater(List<HarvestedFile> files)
    {
        var updates = _project.Updates;
        if (updates is null)
        {
            return;
        }

        var keyPath = Path.GetFullPath(Path.IsPathRooted(updates.PublicKey) ? updates.PublicKey : Path.Combine(_project.ProjectDirectory, updates.PublicKey));
        string pem;
        try
        {
            pem = File.ReadAllText(keyPath);
            FeedSignature.ValidatePublicKey(pem);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Report(Severity.Error, UpdateCodes.PublicKeyUnusable, $"The public key file '{updates.PublicKey}' could not be read ({keyPath}): {ex.Message}");
            return;
        }
        catch (UpdateException ex)
        {
            Report(Severity.Error, UpdateCodes.PublicKeyUnusable, $"The public key file '{updates.PublicKey}' cannot be used: {ex.Message}");
            return;
        }

        var source = UpdaterLocator.Find(UpdaterDirectory);
        if (source is null)
        {
            Report(Severity.Error, UpdateCodes.UpdaterNotFound,
                $"{UpdaterLocator.ExeName} was not found. Build src\\Installo.Updater (dotnet build or dotnet publish) or set {UpdaterLocator.DirectoryVariable} to the folder that holds it.");
            return;
        }

        var stage = Path.Combine(_scratchDirectory, "updater-" + Guid.NewGuid().ToString("N"));
        var staged = new List<HarvestedFile>();
        try
        {
            Directory.CreateDirectory(stage);
            TemporaryDirectories.Add(stage);
            foreach (var file in source.EnumerateFiles("*", SearchOption.AllDirectories)
                         .Where(f => !f.Extension.Equals(".pdb", StringComparison.OrdinalIgnoreCase)))
            {
                var relative = Path.GetRelativePath(source.FullName, file.FullName);
                var target = Path.Combine(stage, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                file.CopyTo(target, overwrite: true);
            }

            var config = new UpdaterConfig
            {
                Product = _project.Product.Name,
                Channel = updates.Channel,
                FeedUrl = updates.Feed,
                CurrentVersion = _version.ToString(),
                UpgradeCode = _project.Product.UpgradeCode,
                PublicKey = pem.Trim() + "\n",
                RequireSignedMsi = _project.Signing is not null,
                CheckOnStart = updates.CheckOnStart,
            };
            File.WriteAllBytes(Path.Combine(stage, UpdaterConfig.FileName), config.ToJsonBytes());
            Harvester.HarvestSet(stage, new FileSet(stage, "Updater", []), _features[0].Id, staged, _diagnostics.Add);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Report(Severity.Error, UpdateCodes.UpdaterStageFailed, $"The updater files could not be prepared: {ex.Message}");
            return;
        }

        foreach (var file in staged)
        {
            if (files.Any(f => string.Equals(f.RelPath, file.RelPath, StringComparison.OrdinalIgnoreCase)))
            {
                Report(Severity.Error, BuildCodes.DuplicateTarget, $"The updater needs '{file.RelPath}', but a file set already installs a file there. Do not use the folder 'Updater' in 'files'.");
                return;
            }
        }

        _hashedFiles.Add(keyPath);
        files.AddRange(staged);
        files.Sort((a, b) =>
        {
            var c = string.Compare(a.RelPath, b.RelPath, StringComparison.OrdinalIgnoreCase);
            return c != 0 ? c : string.CompareOrdinal(a.RelPath, b.RelPath);
        });

        if (_project.Signing is null)
        {
            Report(Severity.Warning, UpdateCodes.MsiNotSignedCheck,
                "The product has updates but no 'signing' section, so the updater cannot check the Authenticode signature of the downloaded MSI. Only the feed signature and the SHA-256 in the feed protect the download. Sign your MSIs and add a signing section.");
        }
        else
        {
            Report(Severity.Warning, UpdateCodes.UpdaterNotSigned,
                $"{UpdaterLocator.ExeName} is packaged as it was found; this build does not sign it. Ship a signed updater build (sign the files in the updater folder before building), or the installer reports an unsigned binary on the customer's machine.");
        }

        if (_project.Scope is InstallScope.PerUser or InstallScope.Dual)
        {
            Report(Severity.Warning, UpdateCodes.UserWritableUpdater,
                "The package can be installed per user, so the updater and installo-updater.json sit in a folder the user (and any program running as the user) can write to. They could be changed to point to another feed or key. Use a per-machine install if that matters.");
        }
    }
}
