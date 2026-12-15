using System.Text.RegularExpressions;
using Installo.Core.Model;

namespace Installo.Core.Outputs;

/// <summary>A public MSI property a package accepts on the msiexec command line.</summary>
/// <param name="Name">Property name (upper case).</param>
/// <param name="Type">Type name: text, password, number, port, path, choice, checkbox, url, email, features or flag.</param>
/// <param name="Default">Default value as written in the project; null or empty when none. May contain <c>[Property]</c> references.</param>
/// <param name="Description">What the property does.</param>
/// <param name="Secret">True when the value is a secret. It is never defaulted or written to a file.</param>
/// <param name="Required">True when the package asks for it and cannot continue empty.</param>
/// <param name="Constraint">Allowed values, range or pattern; null when unrestricted.</param>
public sealed record PublicProperty(
    string Name,
    string Type,
    string? Default,
    string Description,
    bool Secret,
    bool Required,
    string? Constraint)
{
    /// <summary>True when <see cref="Default"/> is a literal that msiexec can take as is (no <c>[Property]</c> reference).</summary>
    public bool HasLiteralDefault => !Secret && !string.IsNullOrEmpty(Default) && !Default.Contains('[', StringComparison.Ordinal);
}

/// <summary>Lists the public properties of a project: INSTALLDIR, <c>properties:</c>, page fields, certificate and service passwords.</summary>
public static partial class PublicPropertyCatalog
{
    [GeneratedRegex(@"^[A-Z][A-Z0-9_.]*$")]
    private static partial Regex PublicName();

    [GeneratedRegex(@"^\[(?<name>[A-Z_][A-Z0-9_.]*)\]$")]
    private static partial Regex PropertyReference();

    /// <summary>Collects the public properties in a stable order, without duplicates (the first definition wins, a secret flag always wins).</summary>
    public static IReadOnlyList<PublicProperty> Collect(InstalloProject project)
    {
        var list = new List<PublicProperty>();

        void Add(PublicProperty property)
        {
            var index = list.FindIndex(p => p.Name == property.Name);
            if (index < 0)
                list.Add(property);
            else if (property.Secret && !list[index].Secret)
                list[index] = list[index] with { Secret = true, Default = null };
        }

        Add(new PublicProperty("INSTALLDIR", "path", project.InstallDir, "Installation folder.", false, false, null));
        if (project.Scope == InstallScope.Dual)
            Add(new PublicProperty("ALLUSERS", "flag", null, "Set to 1 to install for all users (needs administrator rights). Leave empty for a per-user install.", false, false, "1 or empty"));
        if (project.Features.Count > 1)
        {
            var ids = string.Join(", ", project.Features.Where(f => !f.Hidden).Select(f => f.Id));
            Add(new PublicProperty("ADDLOCAL", "features", null, "Comma separated features to install (a feature inside another needs its parent too). Leave empty for the default selection. To leave a default feature out, set REMOVE to its id.", false, false, "feature ids: " + ids + ", or ALL"));
        }

        foreach (var (name, value) in project.Properties.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (PublicName().IsMatch(name))
                Add(new PublicProperty(name, "text", value, "Project property.", false, false, null));
        }

        foreach (var field in project.Pages.SelectMany(p => p.Fields))
        {
            var secret = field.Type == FieldType.Password;
            var description = string.IsNullOrWhiteSpace(field.Hint) ? field.Label : $"{field.Label}. {field.Hint}";
            Add(new PublicProperty(field.Id, TypeName(field.Type), secret ? null : field.Default, description, secret, field.Required, FieldConstraint(field)));
        }

        foreach (var cert in project.Certificates.Where(c => CertificateSpec.IsPfxFile(c.File)))
        {
            var name = cert.PasswordProperty ?? CertificateSpec.DefaultPasswordProperty;
            Add(new PublicProperty(name, "password", null, $"Password of the certificate file {cert.File}.", true, true, null));
        }

        foreach (var service in project.Services)
        {
            var match = service.Password is null ? null : PropertyReference().Match(service.Password);
            if (match is { Success: true })
                Add(new PublicProperty(match.Groups["name"].Value, "password", null, $"Password of the account of service {service.Name}.", true, true, null));
        }

        return list;
    }

    private static string TypeName(FieldType type) => type.ToString().ToLowerInvariant();

    private static string? FieldConstraint(FieldSpec field)
    {
        var parts = new List<string>();
        if (field.Options is { Count: > 0 })
            parts.Add("one of: " + string.Join(", ", field.Options));
        if (field.Min is not null || field.Max is not null)
            parts.Add($"range {field.Min?.ToString() ?? "..."} to {field.Max?.ToString() ?? "..."}");
        if (field.Type == FieldType.Port)
            parts.Add("1 to 65535");
        if (field.Type == FieldType.Checkbox)
            parts.Add("1 or empty");
        if (!string.IsNullOrEmpty(field.Pattern))
            parts.Add("pattern " + field.Pattern);
        if (!string.IsNullOrEmpty(field.When))
            parts.Add("used when " + field.When);
        return parts.Count == 0 ? null : string.Join("; ", parts);
    }
}
