using Installo.Core.Msi.Schema;

namespace Installo.Core.Build.CustomActions;

/// <summary>A device driver package added to the Driver Store by the native driver action (driver.cpp).</summary>
/// <param name="Id">Row id.</param>
/// <param name="Component">Component whose install state drives the driver.</param>
/// <param name="File">The installed <c>.inf</c> as a <c>[#FileKey]</c> reference.</param>
/// <param name="Inf">The path of the <c>.inf</c> relative to the install folder (names the remembered published name in the registry).</param>
/// <param name="Options">Comma separated <c>force</c> and <c>stageOnly</c>, or empty.</param>
/// <param name="UpgradeCode">Upgrade code in braces: the published names are kept per upgrade code, so a major upgrade can replace the old package.</param>
public sealed record DriverRowSpec(string Id, string Component, string File, string Inf, string Options, string UpgradeCode);

public static partial class NativeTables
{
    /// <summary>Table read by the driver scheduler.</summary>
    public static readonly TableDefinition Driver = new("InstalloDriver",
        Key("Driver"),
        ComponentColumn(),
        Text("File", 255, ColumnCategory.Formatted),
        Text("Inf", 255, ColumnCategory.Text),
        Text("Options", 32, ColumnCategory.Text, nullable: true),
        Text("UpgradeCode", 38, ColumnCategory.Guid));
}

public static partial class NativeCustomActions
{
    private static void ValidateDrivers(NativeCustomActionSpecs specs, List<string> problems)
    {
        foreach (var s in specs.Drivers)
        {
            CheckPath(problems, "driver", s.Id, "File", s.File);
            CheckLiteral(problems, "driver", s.Id, "Inf", s.Inf);
        }
    }

    private static object?[] Row(DriverRowSpec s)
    {
        Check(s.Id, s.Component, "driver");
        Required(s.File, "File", s.Id);
        Required(s.Inf, "Inf", s.Id);
        if (s.Options.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Any(o => o is not ("force" or "stageOnly")))
        {
            throw Invalid(s.Id, "has an unknown option (use force or stageOnly)");
        }

        return [s.Id, s.Component, s.File, s.Inf, s.Options.Length == 0 ? null : s.Options, s.UpgradeCode];
    }
}
