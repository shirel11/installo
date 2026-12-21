using System.Globalization;
using System.Text;
using Installo.Core.Model;

namespace Installo.Core.Outputs;

/// <summary>Writes the Markdown IT deployment guide.</summary>
public static class DeploymentGuideWriter
{
    /// <summary>Writes the guide to <paramref name="outputPath"/>.</summary>
    public static void Write(InstalloProject project, MsiInfo info, string outputPath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(outputPath, Render(project, info), new UTF8Encoding(false));
    }

    /// <summary>Builds the guide text.</summary>
    public static string Render(InstalloProject project, MsiInfo info)
    {
        var msi = Path.GetFileName(info.Path);
        var sb = new StringBuilder();
        var nl = "\n";

        void Line(string text = "") => sb.Append(text).Append(nl);
        void Row(params string[] cells) => Line("| " + string.Join(" | ", cells.Select(Cell)) + " |");

        Line($"# {info.ProductName} {info.ProductVersion} - IT deployment guide");
        Line();
        Line("## Product summary");
        Line();
        Row("Item", "Value");
        Row("---", "---");
        Row("Product", info.ProductName);
        Row("Manufacturer", info.Manufacturer);
        Row("Version", info.ProductVersion);
        Row("MSI file", msi);
        Row("ProductCode", $"`{info.ProductCode}`");
        Row("UpgradeCode", $"`{info.UpgradeCode}`");
        Row("PackageCode", $"`{info.PackageCode}`");
        Row("Platform", info.Platform);
        Row("Language (LCID)", info.ProductLanguage);
        Row("SHA-256", $"`{info.Sha256}`");
        if (!string.IsNullOrWhiteSpace(project.Product.Description))
        {
            Row("Description", project.Product.Description!);
        }

        Line();
        Line("## Commands");
        Line();
        Line("Run from an elevated command prompt (per-machine installs need administrator rights).");
        Line();
        Line("```bat");
        Line("rem Silent install");
        Line($"msiexec /i \"{msi}\" /qn /norestart /l*v \"%TEMP%\\{Path.GetFileNameWithoutExtension(msi)}-install.log\"");
        Line();
        Line("rem Silent uninstall (by product code)");
        Line($"msiexec /x {info.ProductCode} /qn /norestart /l*v \"%TEMP%\\{Path.GetFileNameWithoutExtension(msi)}-uninstall.log\"");
        Line();
        Line("rem Silent repair");
        Line($"msiexec /fa {info.ProductCode} /qn /norestart /l*v \"%TEMP%\\{Path.GetFileNameWithoutExtension(msi)}-repair.log\"");
        Line("```");
        Line();
        Line("Add `/l*v <file>` for a verbose log. Pass properties after the options, for example `INSTALLDIR=\"D:\\Apps\\Product\"`.");

        InstanceSection(project, info, msi, Line);

        Line();
        Line("## Public properties");
        Line();
        Row("Property", "Default", "Description");
        Row("---", "---", "---");
        Row("INSTALLDIR", project.InstallDir, "Installation folder.");
        foreach (var (name, value) in project.Properties.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            Row(name, value, "Project property.");
        }

        Line();
        Line("## Exit codes");
        Line();
        Row("Code", "Meaning");
        Row("---", "---");
        Row("0", "Success.");
        Row("1602", "The user cancelled the installation.");
        Row("1603", "Fatal error during installation. Check the verbose log.");
        Row("1618", "Another installation is already in progress. Retry later.");
        Row("1638", "Another version of this product is already installed.");
        Row("1641", "Success, a restart was started by the installer.");
        Row("3010", "Success, a restart is required to finish.");

        Line();
        Line("## Intune");
        Line();
        Line("Use a Windows app (Win32) with the generated `.intunewin` file and these commands:");
        Line();
        Line($"- Install command: `msiexec /i \"{msi}\" /qn /norestart`");
        Line($"- Uninstall command: `msiexec /x {info.ProductCode} /qn /norestart`");
        Line();
        Line("Detection rule: **MSI**");
        Line();
        Row("Field", "Value");
        Row("---", "---");
        Row("MSI product code", $"`{info.ProductCode}`");
        Row("MSI product version check", $"Equals `{info.ProductVersion}` (or greater than or equal to)");

        Line();
        Line("## What is installed");
        Line();
        Line("### Install location");
        Line();
        Line($"`{project.InstallDir}`");
        Line();
        Line($"Install scope: {ScopeText(project.Scope)}");

        Section(sb, "Services", project.Services.Select(s =>
            $"`{s.Name}` ({s.DisplayName ?? s.Name}), executable `{s.Executable}`, account `{s.Account}`, start {s.Start}"));
        Section(sb, "Registry", project.Registry.Select(r =>
            $"`{r.Root.ToString().ToUpperInvariant()}\\{r.Key}` value `{r.Name ?? "(Default)"}` = `{r.Value}` ({r.Type})"));
        Section(sb, "Environment variables", project.Environment.Select(e =>
            $"`{e.Name}` {e.Action.ToString().ToLowerInvariant()} `{e.Value}` ({(e.System ? "machine" : "user")})"));
        Section(sb, "Shortcuts", project.Shortcuts.Select(s =>
            $"`{s.Name}` in {s.Location} pointing to `{s.Target}`"));

        var allChecks = project.Checks.Select(c => ("`" + (c.On ?? "ready") + "`", c))
            .Concat(project.Pages.SelectMany(p => p.Fields.SelectMany(f => f.Checks.Select(c => ($"field `{f.Id}`", c))))).ToList();
        if (allChecks.Count > 0)
        {
            Section(sb, "Checks (validation at Next and again when the install starts)", allChecks.Select(x =>
                $"{x.Item1}: `{CheckSpec.KeyOf(x.c.Kind)}`{(x.c.Severity == CheckSeverity.Warning ? " (warning, the user may continue)" : "")}: {x.c.Message}"));
        }

        if (project.Steps.Count > 0)
        {
            Section(sb, "Steps (in the order they run)", project.Steps.OrderBy(s => s.At).Select(s =>
                $"`{s.Id}` ({(s.At == StepStage.BeforeFiles ? "before the files" : s.At == StepStage.End ? "at the end" : "after the files")}, on {string.Join("/", s.On.Select(p => p.ToString().ToLowerInvariant()))}): {TrialStepText(s)}"));
        }

        Line();
        Line("## Upgrade behavior");
        Line();
        Line("- Major upgrade: a newer version with the same UpgradeCode replaces the installed one.");
        Line(project.Upgrade.AllowDowngrade
            ? "- Downgrades are allowed."
            : "- Downgrades are blocked: installing an older version over a newer one fails.");
        Line(project.Upgrade.AllowSameVersionUpgrade
            ? "- Installing the same version again is treated as an upgrade."
            : "- Installing the same version again is not treated as an upgrade; use repair instead.");
        Line("- An upgrade installs into the folder of the installed version unless INSTALLDIR is given on the command line.");
        if (project.Upgrade.Replace == UpgradeReplace.Changed)
        {
            Line("- An upgrade replaces only the files that changed: the new version is installed over the old one and the old product is removed afterwards.");
        }

        Line();
        Line("## System requirements");
        Line();
        Line("- Operating system: Windows 10 or later.");
        Line($"- Platform: {info.Platform}.");
        Line("- Windows Installer 5.0 or later (included in Windows 10).");
        return sb.ToString();
    }

    /// <summary>How to install, maintain and remove each extra instance. The instance product codes are read from the embedded transforms.</summary>
    private static void InstanceSection(InstalloProject project, MsiInfo info, string msi, Action<string> line)
    {
        if (project.Instances.IsEmpty)
        {
            return;
        }

        var property = project.Instances.Property;
        line("");
        line("## Multiple instances");
        line("");
        line($"The package can be installed several times side by side. The default instance is installed as shown above. Each extra instance is an embedded transform that sets `{property}`, a different ProductCode and UpgradeCode, and its own component GUIDs, so instances do not share files or reference counts.");
        line("");
        line("| Instance | Transform | ProductCode | Product name |");
        line("| --- | --- | --- | --- |");
        foreach (var instance in project.Instances.List)
        {
            var code = InstanceProductCode(info.Path, instance.TransformName);
            line($"| {Cell(instance.Id)} | `{instance.TransformName}` | {(code is null ? "(see the transform)" : "`" + code + "`")} | {Cell(instance.ProductName ?? info.ProductName)} |");
        }

        var first = project.Instances.List[0];
        var firstCode = InstanceProductCode(info.Path, first.TransformName) ?? "{instance product code}";
        line("");
        line("```bat");
        line($"rem Install instance {first.Id} (MSINEWINSTANCE=1 makes it a new product instead of a repair or upgrade of the default instance)");
        line($"msiexec /i \"{msi}\" /qn /norestart MSINEWINSTANCE=1 TRANSFORMS=:{first.TransformName}");
        line("");
        line("rem Repair or remove an instance: use its own ProductCode, without the transform");
        line($"msiexec /fa {firstCode} /qn /norestart");
        line($"msiexec /x {firstCode} /qn /norestart");
        line("");
        line("rem Upgrade an instance with a newer MSI: pass the same transform, without MSINEWINSTANCE");
        line($"msiexec /i \"{msi}\" /qn /norestart TRANSFORMS=:{first.TransformName}");
        line("```");
        line("");
        line("Windows Installer remembers the transform of each instance, so /x and /fa need only the instance ProductCode. Names that must differ per instance (service names, registry keys) can use `[" + property + "]`.");
    }

    private static string? InstanceProductCode(string msiPath, string transformName)
    {
        var work = Path.Combine(Path.GetTempPath(), "installo-guide-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(work);
            var copy = Transforms.TransformInspector.ApplyToCopy(msiPath, ":" + transformName, work);
            using var db = Msi.MsiDatabase.OpenReadOnly(copy);
            foreach (var record in db.Query("SELECT `Value` FROM `Property` WHERE `Property` = 'ProductCode'"))
            {
                using (record)
                {
                    return record.GetString(1);
                }
            }

            return null;
        }
        catch (Exception ex) when (ex is Msi.MsiException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            try
            {
                Directory.Delete(work, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Scratch folder in the temp directory; harmless.
            }
        }
    }

    private static void Section(StringBuilder sb, string title, IEnumerable<string> items)
    {
        var list = items.ToList();
        sb.Append("\n### ").Append(title).Append("\n\n");
        if (list.Count == 0)
        {
            sb.Append("None.\n");
            return;
        }

        foreach (var item in list)
        {
            sb.Append("- ").Append(item).Append('\n');
        }
    }

    private static string TrialStepText(StepSpec step) => Build.EmbeddedUi.TrialStep.Describe(step) + (step.Kind == StepKind.Delete ? " (cannot be undone)" : step.Owns ? " (removed again on uninstall, only what the setup created)" : "");

    private static string ScopeText(InstallScope scope) => scope switch
    {
        InstallScope.PerMachine => "per-machine (all users, needs administrator rights).",
        InstallScope.PerUser => "per-user (current user, no elevation).",
        _ => "dual (per-user by default; add `ALLUSERS=1 MSIINSTALLPERUSER=` for all users).",
    };

    private static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
}
