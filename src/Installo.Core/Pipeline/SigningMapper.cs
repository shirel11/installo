using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Signing;

namespace Installo.Core.Pipeline;

/// <summary>Maps the YAML <c>signing:</c> section to <see cref="SigningOptions"/>.</summary>
public static class SigningMapper
{
    /// <summary>
    /// Converts <paramref name="spec"/>. A relative PFX path is resolved against <paramref name="yamlDirectory"/>.
    /// Only the name of the password environment variable is carried over, never a password.
    /// Returns null options and an error diagnostic (INS5002) when the provider is unknown.
    /// </summary>
    /// <param name="spec">The YAML signing section, or null.</param>
    /// <param name="yamlDirectory">Folder of the YAML file.</param>
    /// <returns>The options (null when signing is off) and an error when the provider is unknown.</returns>
    public static (SigningOptions? Options, Diagnostic? Error) Map(SigningSpec? spec, string yamlDirectory)
    {
        if (spec is null)
            return (null, null);

        var provider = spec.Provider.Trim().ToLowerInvariant() switch
        {
            "certificatestore" => SigningProvider.CertificateStore,
            "pfxfile" => SigningProvider.PfxFile,
            "azureartifactsigning" => SigningProvider.AzureArtifactSigning,
            "command" => SigningProvider.Command,
            _ => SigningProvider.None,
        };
        if (provider == SigningProvider.None)
        {
            return (null, new Diagnostic(SigningCodes.InvalidOptions, Severity.Error,
                $"Unknown signing provider '{spec.Provider}'. Use certificateStore, pfxFile, azureArtifactSigning or command."));
        }

        var options = new SigningOptions
        {
            Provider = provider,
            Thumbprint = spec.Thumbprint,
            MachineStore = spec.MachineStore,
            PfxPath = string.IsNullOrWhiteSpace(spec.PfxFile) ? null : Path.GetFullPath(Path.Combine(yamlDirectory, spec.PfxFile)),
            PfxPasswordEnvVar = spec.PfxPasswordEnv,
            Endpoint = spec.Endpoint,
            Account = spec.Account,
            CertificateProfile = spec.CertificateProfile,
            CommandTemplate = spec.Command,
            TimestampUrl = spec.TimestampUrl ?? SigningOptions.AutoTimestamp,
        };
        return (options, null);
    }
}
