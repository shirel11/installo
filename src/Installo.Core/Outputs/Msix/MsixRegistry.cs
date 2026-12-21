using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Installo.Core.Outputs.Msix;

/// <summary>
/// Writes the registry values of a project into the package hives: HKLM\SOFTWARE into <c>Registry.dat</c>
/// (<c>REGISTRY\MACHINE\SOFTWARE</c>) and HKCU\SOFTWARE into <c>User.dat</c> (<c>REGISTRY\USER\[{AppVCurrentUserSID}]\SOFTWARE</c>). The app sees them
/// merged with the real registry. A hive is created with <c>RegLoadAppKey</c>, which needs no administrator rights.
/// </summary>
public static partial class MsixRegistry
{
    private const string MachineRoot = @"REGISTRY\MACHINE\SOFTWARE";
    private const string UserRoot = @"REGISTRY\USER\[{AppVCurrentUserSID}]\SOFTWARE";

    /// <summary>Writes <c>Registry.dat</c> and <c>User.dat</c> into <paramref name="layout"/> when the project has values for them.</summary>
    /// <param name="project">The project.</param>
    /// <param name="layout">The package folder.</param>
    /// <param name="diagnostics">Receives a summary and the values that could not be written.</param>
    public static void Write(InstalloProject project, string layout, List<Diagnostic> diagnostics)
    {
        if (project.Registry.Count == 0)
            return;

        var machine = new List<(string Key, RegistrySpec Value)>();
        var user = new List<(string Key, RegistrySpec Value)>();
        var skipped = new List<string>();
        foreach (var value in project.Registry)
        {
            var root = value.Root == RegistryRoot.Hkmu ? project.Scope == InstallScope.PerUser ? RegistryRoot.Hkcu : RegistryRoot.Hklm : value.Root;
            var key = value.Key.Trim('\\');
            var where = $@"{value.Root.ToString().ToUpperInvariant()}\{key}{(value.Name is null ? "" : " " + value.Name)}";
            if (!key.StartsWith(@"Software\", StringComparison.OrdinalIgnoreCase) && !key.Equals("Software", StringComparison.OrdinalIgnoreCase))
                skipped.Add($"{where} (only SOFTWARE keys)");
            else if (root is not (RegistryRoot.Hklm or RegistryRoot.Hkcu))
                skipped.Add($"{where} (only HKLM and HKCU)");
            else if (value.Value.Contains('[', StringComparison.Ordinal) || value.Name?.Contains('[', StringComparison.Ordinal) == true)
                skipped.Add($"{where} (installer properties such as [INSTALLDIR] are not resolved in a package)");
            else
                (root == RegistryRoot.Hklm ? machine : user).Add((key.Length > 8 ? key[9..] : "", value));
        }

        var written = 0;
        try
        {
            written += WriteHive(Path.Combine(layout, "Registry.dat"), MachineRoot, machine, skipped);
            written += WriteHive(Path.Combine(layout, "User.dat"), UserRoot, user, skipped);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            diagnostics.Add(new Diagnostic(MsixCodes.Registry, Severity.Warning, $"The registry values could not be written to the package hives: {ex.Message}"));
            return;
        }

        if (written > 0)
        {
            diagnostics.Add(new Diagnostic(MsixCodes.RegistryHive, Severity.Info,
                $"{written} registry value(s) are in the package (HKLM in Registry.dat, HKCU in User.dat). The app sees them; other programs do not."));
        }

        if (skipped.Count > 0)
        {
            diagnostics.Add(new Diagnostic(MsixCodes.Registry, Severity.Warning,
                $"{skipped.Count} registry value(s) are not in the package: " + string.Join("; ", skipped.Take(10)) + (skipped.Count > 10 ? "; ..." : "") + "."));
        }
    }

    private static int WriteHive(string file, string root, List<(string Key, RegistrySpec Value)> values, List<string> skipped)
    {
        if (values.Count == 0)
            return 0;

        // The hive and its transaction logs are written in a scratch folder; only the hive goes into the package.
        var scratch = Path.Combine(Path.GetTempPath(), "installo-hive-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        var written = 0;
        try
        {
            var hive = Path.Combine(scratch, "hive.dat");
            var rc = RegLoadAppKey(hive, out var handle, KeyAllAccess, 0, 0);
            if (rc != 0)
                throw new Win32Exception(rc);

            using (var top = RegistryKey.FromHandle(handle))
            {
                foreach (var (key, value) in values)
                {
                    if (!TryConvert(value, out var data, out var kind))
                    {
                        skipped.Add($@"{value.Key}\{value.Name} (the {value.Type} value '{value.Value}' is not valid)");
                        continue;
                    }

                    using var target = top.CreateSubKey(key.Length == 0 ? root : root + "\\" + key, true);
                    target.SetValue(value.Name ?? "", data, kind);
                    written++;
                }

                top.Flush();
            }

            if (written > 0)
                File.Copy(hive, file, true);
            return written;
        }
        finally
        {
            try
            {
                Directory.Delete(scratch, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A hive log that Windows still holds is harmless in the temp folder.
            }
        }
    }

    /// <summary>Converts the text of a registry value to the data and kind <see cref="RegistryKey.SetValue(string, object, RegistryValueKind)"/> takes.</summary>
    internal static bool TryConvert(RegistrySpec value, out object data, out RegistryValueKind kind)
    {
        var text = value.Value.Trim();
        var hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        var number = hex ? text[2..] : text;
        var style = hex ? NumberStyles.AllowHexSpecifier : NumberStyles.AllowLeadingSign;
        switch (value.Type)
        {
            case RegistryValueType.Dword when long.TryParse(number, style, CultureInfo.InvariantCulture, out var dword) && dword is >= int.MinValue and <= uint.MaxValue:
                (data, kind) = (unchecked((int)(uint)(dword & 0xFFFFFFFF)), RegistryValueKind.DWord);
                return true;
            case RegistryValueType.Qword when long.TryParse(number, style, CultureInfo.InvariantCulture, out var qword):
                (data, kind) = (qword, RegistryValueKind.QWord);
                return true;
            case RegistryValueType.Binary when Digits(text) is { Length: var n } digits && n % 2 == 0 && digits.All(Uri.IsHexDigit):
                (data, kind) = (Convert.FromHexString(Digits(text)), RegistryValueKind.Binary);
                return true;
            case RegistryValueType.MultiString:
                (data, kind) = (value.Value.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries), RegistryValueKind.MultiString);
                return true;
            case RegistryValueType.ExpandString:
                (data, kind) = (value.Value, RegistryValueKind.ExpandString);
                return true;
            case RegistryValueType.String:
                (data, kind) = (value.Value, RegistryValueKind.String);
                return true;
            default:
                (data, kind) = (value.Value, RegistryValueKind.Unknown);
                return false;
        }
    }

    // Binary values may separate the bytes with blanks, commas or hyphens, like in the MSI.
    private static string Digits(string text) => string.Concat(text.Where(c => c is not (' ' or ',' or '-')));

    private const int KeyAllAccess = 0xF003F;

    [LibraryImport("advapi32.dll", EntryPoint = "RegLoadAppKeyW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int RegLoadAppKey(string file, out SafeRegistryHandle key, int desired, int options, int reserved);
}
