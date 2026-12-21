using System.Text.RegularExpressions;

namespace Installo.Core.Build.CustomActions;

public static partial class NativeCustomActions
{
    private static readonly Regex IisPropertyName = new("^[A-Za-z_][A-Za-z0-9_.]*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static void ValidateIis(NativeCustomActionSpecs specs, List<string> problems)
    {
        foreach (var s in specs.IisItems)
        {
            CheckLiteral(problems, "IIS item", s.Id, "Name", s.Name);
            CheckLiteral(problems, "IIS item", s.Id, "Path", s.Path);
            CheckControl(problems, "IIS item", s.Id, "PhysicalPath", s.PhysicalPath, expanded: true);
            CheckLiteral(problems, "IIS item", s.Id, "AppPool", s.AppPool);
            CheckControl(problems, "IIS item", s.Id, "Bindings", s.Bindings, expanded: true);
            CheckControl(problems, "IIS item", s.Id, "Account", s.Account, expanded: true);
            CheckLiteral(problems, "IIS item", s.Id, "PasswordProperty", s.PasswordProperty);
            CheckLiteral(problems, "IIS item", s.Id, "RecycleAt", s.RecycleAt);
            CheckLiteral(problems, "IIS item", s.Id, "Section", s.Section);
            CheckControl(problems, "IIS item", s.Id, "Setting", s.Setting, expanded: false); // regular expressions may hold '[': not a reference here
        }
    }

    private static object?[] Row(IisItemSpec s)
    {
        Check(s.Id, s.Component, "IIS item");
        Required(s.Name, "Name", s.Id);
        switch (s.Kind)
        {
            case IisItemKind.Pool:
                if (s.Identity is not ("ApplicationPoolIdentity" or "LocalService" or "NetworkService" or "LocalSystem" or "SpecificUser"))
                {
                    throw Invalid(s.Id, "needs an identity (ApplicationPoolIdentity, LocalService, NetworkService, LocalSystem or SpecificUser)");
                }

                if (s.Identity == "SpecificUser")
                {
                    Required(s.Account, "Account", s.Id);
                    if (s.PasswordProperty is null || !IisPropertyName.IsMatch(s.PasswordProperty))
                    {
                        throw Invalid(s.Id, "needs the name of the property that holds the password");
                    }
                }
                else if (s.Account is not null || s.PasswordProperty is not null)
                {
                    throw Invalid(s.Id, "has an account or a password for a built-in identity");
                }

                break;
            case IisItemKind.Site:
                Required(s.PhysicalPath, "PhysicalPath", s.Id);
                Required(s.Bindings, "Bindings", s.Id);
                break;
            case IisItemKind.App:
            case IisItemKind.VDir:
                Required(s.Path, "Path", s.Id);
                Required(s.PhysicalPath, "PhysicalPath", s.Id);
                if (!s.Path!.StartsWith('/') || s.Path.Length < 2)
                {
                    throw Invalid(s.Id, "needs a URL path that starts with '/', for example /acme");
                }

                break;
            case IisItemKind.Config:
                Required(s.Section, "Section", s.Id);
                Required(s.Setting, "Setting", s.Id);
                if (!s.Setting!.StartsWith("set|", StringComparison.Ordinal) && !s.Setting.StartsWith("add|", StringComparison.Ordinal))
                {
                    throw Invalid(s.Id, "needs a setting that starts with set| or add|");
                }

                break;
        }

        return
        [
            s.Id, s.Component, s.Kind.ToString(), s.Name, s.Path, s.PhysicalPath, s.AppPool, s.Bindings, s.Runtime, s.Pipeline, s.Identity, s.Account,
            s.PasswordProperty, s.StartMode, s.IdleMinutes?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            s.RecycleMinutes?.ToString(System.Globalization.CultureInfo.InvariantCulture), s.RecycleAt, s.Reuse ? "Reuse" : "Fail", s.Section, s.Setting,
        ];
    }
}
