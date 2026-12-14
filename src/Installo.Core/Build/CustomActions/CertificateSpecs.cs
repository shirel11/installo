using System.Text.RegularExpressions;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build.CustomActions;

/// <summary>A certificate added to a Windows certificate store on install and removed on uninstall, only when this package added it.</summary>
/// <param name="Id">Row id.</param>
/// <param name="Component">Component whose install state drives the certificate.</param>
/// <param name="Store">Store name: Root, CA, My, TrustedPeople or TrustedPublisher.</param>
/// <param name="Pfx">True when <paramref name="DataBase64"/> is a PFX (private key), false for a DER certificate.</param>
/// <param name="Name">File name, only for log messages.</param>
/// <param name="DataBase64">Base64 of the DER certificate or of the PFX file.</param>
/// <param name="PasswordProperty">PFX only: name of the public property that holds the password at install time.</param>
/// <param name="CurrentUser">True for a CurrentUser store (runs as the installing user); false for LocalMachine (runs as SYSTEM).</param>
public sealed record CertificateRowSpec(
    string Id,
    string Component,
    string Store,
    bool Pfx,
    string Name,
    string DataBase64,
    string? PasswordProperty = null,
    bool CurrentUser = false)
{
    /// <summary>The store names the native action accepts.</summary>
    public static IReadOnlyList<string> StoreNames { get; } = ["Root", "CA", "My", "TrustedPeople", "TrustedPublisher"];

    private static readonly Regex PropertyName = new("^[A-Z_][A-Z0-9_.]*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal object?[] ToRow()
    {
        if (!StoreNames.Contains(Store, StringComparer.Ordinal))
        {
            throw new ArgumentException($"'{Id}' has the store '{Store}': use {string.Join(", ", StoreNames)}.");
        }

        if (string.IsNullOrWhiteSpace(Name) || string.IsNullOrWhiteSpace(DataBase64))
        {
            throw new ArgumentException($"'{Id}' needs a file name and certificate data.");
        }

        try
        {
            if (Convert.FromBase64String(DataBase64).Length == 0)
            {
                throw new FormatException();
            }
        }
        catch (FormatException)
        {
            throw new ArgumentException($"'{Id}' has certificate data that is not base64.");
        }

        if (Pfx != (PasswordProperty is not null))
        {
            throw new ArgumentException($"'{Id}' {(Pfx ? "is a PFX and needs a password property" : "is not a PFX and cannot have a password property")}.");
        }

        if (PasswordProperty is { Length: > 0 } property && (property.Length > 72 || !PropertyName.IsMatch(property)))
        {
            throw new ArgumentException($"'{Id}' has the password property '{property}', which is not a valid public property name.");
        }

        return [Id, Component, Store, Pfx ? "Pfx" : "Cer", Name, DataBase64, PasswordProperty];
    }

    internal static TableDefinition TableOf(bool currentUser) => currentUser ? NativeTables.UserCertificate : NativeTables.Certificate;
}
