using Installo.Core.Build;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for the optional 'certificates' section.
public static partial class ProjectParser
{
    private static CertificateSpec? ReadCertificate(ParseContext ctx, YamlNode item, ISet<string> featureIds)
    {
        if (!AsMap(ctx, item, "certificates", out var node))
        {
            return null;
        }

        // 'password' and 'pfxPassword' are accepted as keys only to explain why they are refused.
        var map = new MapReader(ctx, node, "certificates[]", "file", "store", "location", "passwordProperty", "password", "pfxPassword", "feature");
        var file = map.String("file", required: true);
        var storeText = map.String("store", required: true);
        var location = map.Enum("location", CertificateLocation.LocalMachine);
        var passwordProperty = map.String("passwordProperty");
        var feature = CheckFeature(ctx, map, featureIds);

        foreach (var key in new[] { "password", "pfxPassword" })
        {
            if (map.Get(key) is { } secret)
            {
                ctx.Error(ParseCodes.LiteralSecret,
                    $"Do not put the PFX password in the YAML file. Set 'passwordProperty' to the name of a property (for example CERT_PASSWORD) and pass its value when installing: msiexec /i app.msi CERT_PASSWORD=...",
                    secret);
            }
        }

        var store = CertificateStore.My;
        var storeOk = false;
        if (storeText is not null)
        {
            if (MapReader.Enum<CertificateStore>(storeText, out store))
            {
                storeOk = true;
            }
            else
            {
                var valid = string.Join(", ", Enum.GetValues<CertificateStore>().Select(MapReader.Display));
                ctx.Error(ParseCodes.InvalidEnum, $"Invalid value '{storeText}' for 'certificates[].store'. Valid values: {valid}.", map.Get("store")!);
            }
        }

        if (file is not null && !CertificateSpec.IsCertificateFile(file))
        {
            ctx.Error(FontCertificateCodes.CertificateExtension,
                $"Cannot read certificate file '{file}'. Use .cer, .crt, .pem or .der for a public certificate, or .pfx or .p12 for a certificate with its private key.", map.Get("file")!);
        }

        if (passwordProperty is not null)
        {
            if (file is not null && !CertificateSpec.IsPfxFile(file))
            {
                ctx.Error(FontCertificateCodes.PasswordPropertyNotForCer, "'certificates[].passwordProperty' is only for .pfx and .p12 files.", map.Get("passwordProperty")!);
            }
            else if (!IsPublicPropertyName(passwordProperty))
            {
                ctx.Error(FontCertificateCodes.PasswordPropertyInvalid,
                    $"'{passwordProperty}' is not a valid public property name. Use UPPER CASE letters, digits, '_' or '.', starting with a letter or '_' (for example CERT_PASSWORD).",
                    map.Get("passwordProperty")!);
            }
        }

        return file is null || !storeOk ? null : new CertificateSpec(file, store, location, passwordProperty, feature);
    }

    private static bool IsPublicPropertyName(string name) =>
        name.Length is > 0 and <= 72
        && (name[0] is (>= 'A' and <= 'Z') or '_')
        && name.All(c => c is (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '.');
}
