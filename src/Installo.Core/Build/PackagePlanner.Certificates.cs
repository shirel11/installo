using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Installo.Core.Build.CustomActions;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>Certificates (<c>certificates:</c> in the YAML file), installed by the native certificate custom actions.</summary>
/// <remarks>
/// The certificate (DER, normalised from PEM when needed) or the PFX file is stored base64 in the InstalloCertificate table. A PFX
/// password is never stored: the row names a hidden public property, and the value is passed when installing (<c>msiexec /i app.msi CERT_PASSWORD=...</c>).
/// That property goes into MsiHiddenProperties (logs show it as asterisks) and SecureCustomProperties. LocalMachine certificates need a
/// per-machine package (the action runs as SYSTEM). CurrentUser certificates run as the installing user. A certificate that was in the store
/// before the install is never removed on uninstall (the native action only removes what it recorded as added).
/// Component choice: an HKLM key-path component per feature (like firewall port rules), or an HKCU one for CurrentUser certificates in a
/// package that is not per-machine.
/// </remarks>
internal sealed partial class PackagePlanner
{
    private static readonly string[] CertificateStoreNames = ["Root", "CA", "My", "TrustedPeople", "TrustedPublisher"];

    private List<CertificateRowSpec> BuildCertificates()
    {
        var result = new List<CertificateRowSpec>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cert in _project.Certificates)
        {
            var what = $"The certificate '{cert.File}'";
            var location = cert.Location == CertificateLocation.LocalMachine ? "LocalMachine" : "CurrentUser";
            var store = CertificateStoreNames[(int)cert.Store];
            var pfx = CertificateSpec.IsPfxFile(cert.File);

            if (cert.Location == CertificateLocation.LocalMachine && _project.Scope != InstallScope.PerMachine)
            {
                Report(Severity.Error, FontCertificateCodes.CertificateNeedsPerMachine,
                    $"{what} goes to the LocalMachine store, which needs a per-machine package (administrator rights). Set 'scope: perMachine', or use 'location: currentUser'.");
                continue;
            }

            var full = Path.GetFullPath(Path.IsPathRooted(cert.File) ? cert.File : Path.Combine(_project.ProjectDirectory, cert.File));
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(full);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Report(Severity.Error, FontCertificateCodes.CertificateFileProblem,
                    $"{what} could not be read (looked for '{full}'): {ex.Message} Paths are relative to the YAML file.");
                continue;
            }

            string identity;
            byte[] data;
            if (pfx)
            {
                if (!TryValidatePfx(bytes, out var problem))
                {
                    Report(Severity.Error, FontCertificateCodes.CertificateFileProblem, $"{what} is not a valid PFX (PKCS#12) file: {problem}");
                    continue;
                }

                data = bytes;
                identity = "pfx|" + full.ToLowerInvariant();
            }
            else
            {
                if (!TryReadCertificate(bytes, out data, out var thumbprint, out var problem))
                {
                    Report(Severity.Error, FontCertificateCodes.CertificateFileProblem, $"{what} is not a valid certificate: {problem}");
                    continue;
                }

                identity = "cer|" + thumbprint;
            }

            if (!seen.Add($"{location}|{store}|{identity}"))
            {
                Report(Severity.Error, FontCertificateCodes.CertificateDuplicate, $"{what} is listed twice for {location}\\{store}.");
                continue;
            }

            string? passwordProperty = null;
            if (pfx)
            {
                passwordProperty = cert.PasswordProperty ?? CertificateSpec.DefaultPasswordProperty;
                if (_project.Properties.ContainsKey(passwordProperty) || IsReservedPropertyName(passwordProperty))
                {
                    Report(Severity.Error, FontCertificateCodes.CertificatePasswordPropertyClash,
                        $"The PFX password property '{passwordProperty}' of {what} is also defined in 'properties' or is reserved. A property in 'properties' is written into the MSI, which would store the password there. Choose another name for 'passwordProperty' and leave it out of 'properties'.");
                    continue;
                }

                _hiddenProperties.Add(passwordProperty);
                _secureProperties.Add(passwordProperty);
                Report(Severity.Warning, FontCertificateCodes.CertificatePfxInPackage,
                    $"{what} is a PFX, so the private key is stored inside the MSI, protected only by the PFX password; anyone who has the MSI can try to guess that password offline. Prefer a .cer file (public certificate only) when the private key is not needed on the target machines. The password is passed at install time as {passwordProperty}=<password>.");
            }

            LintCertificate(cert, what);
            var feature = ResolveFeature(cert.Feature, what);
            if (feature is null)
            {
                continue;
            }

            var userScoped = cert.Location == CertificateLocation.CurrentUser;
            var component = userScoped && _project.Scope != InstallScope.PerMachine
                ? EnsureUserCertificateComponent(feature)
                : EnsureNativeComponent(userScoped ? "usercertificate" : "certificate", feature);
            _hashedFiles.Add(full);
            result.Add(new CertificateRowSpec(Claim(_otherIds, $"cert_{store}_{Path.GetFileNameWithoutExtension(cert.File)}"), component, store, pfx,
                Fit(Path.GetFileName(cert.File), 255, what), Convert.ToBase64String(data), passwordProperty, userScoped));
        }

        return result;
    }

    private void LintCertificate(CertificateSpec cert, string what)
    {
        if (cert.Store == CertificateStore.Root && cert.Location == CertificateLocation.LocalMachine)
        {
            Report(Severity.Warning, FontCertificateCodes.CertificateRootStore,
                $"{what} is added to LocalMachine\\Root. Every user and service on the machine will then trust everything this certificate issues (TLS, code signing, email). Only do this for a certificate authority you control and are allowed to deploy; if a private key of that authority leaks, every machine with this package is exposed.");
        }

        if (cert.Location == CertificateLocation.CurrentUser && cert.Store == CertificateStore.Root)
        {
            Report(Severity.Warning, FontCertificateCodes.CertificateCurrentUserRoot,
                $"{what} is added to CurrentUser\\Root. Windows shows a security warning that the user must confirm when a certificate is added to this store, so the install is not silent. Use a per-machine package with 'location: localMachine' for a silent install.");
        }

        if (cert.Location == CertificateLocation.CurrentUser && _project.Scope == InstallScope.PerMachine)
        {
            Report(Severity.Warning, FontCertificateCodes.CertificateCurrentUserInMachinePackage,
                $"{what} is added to a CurrentUser store in a per-machine package. It is added only for the account that runs the installer (which may be the administrator account, not the person who uses the app), and other users do not get it.");
        }
    }

    /// <summary>Dedicated HKCU key-path component for CurrentUser certificates in a package that is not per-machine.</summary>
    private string EnsureUserCertificateComponent(string feature)
    {
        var key = "usercertificate-hkcu|" + feature;
        if (_nativeComponents.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var componentId = Claim(_componentIds, $"c_usercertificate_{feature}");
        var registryId = Claim(_otherIds, "reg_" + componentId);
        _rows.Add(MsiTables.Component, componentId, ComponentGuid($"native|usercertificate-hkcu|{feature}"), "INSTALLDIR", ComponentAttributes(true), null, registryId);
        _rows.Add(MsiTables.Registry, registryId, 1, UserKey, componentId, "#1", componentId);
        _rows.Add(MsiTables.FeatureComponents, feature, componentId);
        _nativeComponents[key] = componentId;
        return componentId;
    }

    /// <summary>Checks the outer PKCS#12 structure (PFX ::= SEQUENCE { version INTEGER 3, authSafe ContentInfo, macData OPTIONAL }). The contents are encrypted, so they cannot be read without the password.</summary>
    private static bool TryValidatePfx(byte[] bytes, out string problem)
    {
        problem = "";
        try
        {
            var reader = new AsnReader(bytes, AsnEncodingRules.BER);
            var pfx = reader.ReadSequence();
            reader.ThrowIfNotEmpty();
            if (!pfx.TryReadInt32(out var version) || version != 3)
            {
                problem = "the PKCS#12 version is not 3.";
                return false;
            }

            pfx.ReadSequence();
            return true;
        }
        catch (Exception ex) when (ex is AsnContentException or InvalidOperationException)
        {
            problem = ex.Message;
            return false;
        }
    }

    /// <summary>Reads a DER or PEM certificate and returns its DER bytes and SHA-1 thumbprint.</summary>
    private static bool TryReadCertificate(byte[] bytes, out byte[] der, out string thumbprint, out string problem)
    {
        der = [];
        thumbprint = "";
        problem = "";
        try
        {
            if (bytes.Length > 0 && bytes[0] != 0x30)
            {
                var text = Encoding.UTF8.GetString(bytes);
                if (!PemEncoding.TryFind(text, out var fields) || !text[fields.Label].Equals("CERTIFICATE", StringComparison.Ordinal))
                {
                    problem = "the file is neither a DER certificate nor a PEM file with a CERTIFICATE block.";
                    return false;
                }

                der = Convert.FromBase64String(text[fields.Base64Data].ToString());
            }
            else
            {
                der = bytes;
            }

            using var certificate = X509CertificateLoader.LoadCertificate(der);
            thumbprint = certificate.Thumbprint;
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            problem = ex.Message;
            return false;
        }
    }
}
