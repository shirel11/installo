using System.Globalization;

namespace Installo.Core.Bundle;

/// <summary>What the detection rules need from the machine. The native bootstrapper implements the same questions with Win32 calls.</summary>
public interface IDetectionProbe
{
    /// <summary>The registry value as text (a DWORD as decimal), or null when the value does not exist.</summary>
    string? RegistryValue(string hive, string view, string key, string value);

    /// <summary>True when the registry key exists.</summary>
    bool RegistryKeyExists(string hive, string view, string key);

    /// <summary>The file version (dotted), an empty string when the file has no version resource, or null when the file is missing.</summary>
    string? FileVersion(string path);

    /// <summary>Versions of the installed MSI products that match a product code or an upgrade code.</summary>
    IReadOnlyList<string> MsiProductVersions(string? productCode, string? upgradeCode);

    /// <summary><c>running</c>, <c>stopped</c> (any other state), or null when the service does not exist.</summary>
    string? ServiceState(string name);

    /// <summary>DriverVer versions of the Driver Store packages whose original .inf name is <paramref name="inf"/>.</summary>
    IReadOnlyList<string> DriverVersions(string inf);

    /// <summary>True when a .NET shared framework of the major version is installed.</summary>
    bool DotnetShared(string framework, int major, string arch);

    /// <summary>True when an MSIX package family is installed.</summary>
    bool AppxInstalled(string packageFamily);
}

/// <summary>Result of judging an installer run (see <see cref="PostInstallVerifier.Judge"/>).</summary>
public enum InstallVerdict
{
    /// <summary>The exit code is not a success code.</summary>
    InstallFailed,

    /// <summary>Success code, and detection passes (or there are no rules to check).</summary>
    Verified,

    /// <summary>Success code but the product is not detected: stop with an error.</summary>
    NotDetected,

    /// <summary>Restart-required code, not detected yet, and <c>verifyAfterReboot</c> is set: warn and force a restart prompt.</summary>
    NotDetectedUntilReboot,
}

/// <summary>The post install verification rule, shared with the native bootstrapper (Engine.cpp).</summary>
public static class PostInstallVerifier
{
    /// <summary>Exit code of setup.exe when an installer reported success but its detection rule still fails.</summary>
    public const int VerificationFailedExitCode = 20701;

    /// <summary>Decides what to do after an installer returned <paramref name="exitCode"/>.</summary>
    public static InstallVerdict Judge(long exitCode, IReadOnlyList<long> success, IReadOnlyList<long> reboot, bool detectionRulesExist, bool detected, bool verifyAfterReboot)
    {
        if (!success.Contains(exitCode))
        {
            return InstallVerdict.InstallFailed;
        }

        if (!detectionRulesExist || detected)
        {
            return InstallVerdict.Verified;
        }

        return verifyAfterReboot && reboot.Contains(exitCode) ? InstallVerdict.NotDetectedUntilReboot : InstallVerdict.NotDetected;
    }
}

/// <summary>Evaluates detection rules. The reference semantics of Detect.cpp in the bootstrapper.</summary>
public static class DetectionEvaluator
{
    /// <summary>True when the spec passes: no rules means "not installed".</summary>
    public static bool IsInstalled(DetectionSpec spec, IDetectionProbe probe) =>
        spec.Rules.Count > 0 && (spec.Match == "any" ? spec.Rules.Any(r => Evaluate(r, probe)) : spec.Rules.All(r => Evaluate(r, probe)));

    /// <summary>Evaluates one rule.</summary>
    public static bool Evaluate(DetectionRule rule, IDetectionProbe probe) => rule.Type switch
    {
        "registryValue" => Registry(rule, probe),
        "dotnetSharedFramework" => probe.DotnetShared(rule.Framework ?? "", rule.Major ?? 0, rule.Arch ?? "x64"),
        "appxPackageFamily" => probe.AppxInstalled(rule.PackageFamily ?? ""),
        "file" => probe.FileVersion(rule.Path ?? "") is { } v && (rule.MinVersion is null || (v.Length > 0 && VersionAtLeast(v, rule.MinVersion))),
        "msiProduct" => probe.MsiProductVersions(rule.ProductCode, rule.UpgradeCode).Any(v => rule.MinVersion is null || VersionAtLeast(v, rule.MinVersion)),
        "service" => probe.ServiceState(rule.ServiceName ?? "") is { } state && (rule.State != "running" || state == "running"),
        "driver" => probe.DriverVersions(rule.Inf ?? "").Any(v => rule.MinVersion is null || VersionAtLeast(v, rule.MinVersion)),
        _ => false,
    };

    /// <summary>A short text for the error "reported success but was not found: ...".</summary>
    public static string Describe(DetectionRule rule) => rule.Type switch
    {
        "registryValue" => $"{rule.Hive}\\{rule.Key}" + (string.IsNullOrEmpty(rule.Value) ? "" : $"\\{rule.Value}")
            + rule.Op switch { "versionAtLeast" => $" >= {rule.Data}", "stringEquals" => $" = {rule.Data}", _ => "" },
        "dotnetSharedFramework" => $"{rule.Framework} {rule.Major}.x ({rule.Arch})",
        "appxPackageFamily" => $"package {rule.PackageFamily}",
        "file" => $"file {rule.Path}" + (rule.MinVersion is null ? "" : $" >= {rule.MinVersion}"),
        "msiProduct" => $"MSI product {rule.ProductCode ?? rule.UpgradeCode}" + (rule.MinVersion is null ? "" : $" >= {rule.MinVersion}"),
        "service" => $"service {rule.ServiceName} ({rule.State ?? "exists"})",
        "driver" => $"driver {rule.Inf}" + (rule.MinVersion is null ? "" : $" >= {rule.MinVersion}"),
        _ => rule.Type,
    };

    /// <summary>Compares dotted versions numerically (missing parts are 0).</summary>
    public static bool VersionAtLeast(string actual, string wanted)
    {
        var a = Parts(actual);
        var w = Parts(wanted);
        for (var i = 0; i < 4; i++)
        {
            if (a[i] != w[i])
            {
                return a[i] > w[i];
            }
        }

        return true;
    }

    private static long[] Parts(string text)
    {
        var result = new long[4];
        var start = text.TakeWhile(c => !char.IsAsciiDigit(c)).Count();
        var pieces = text[start..].Split('.');
        for (var i = 0; i < 4 && i < pieces.Length; i++)
        {
            var digits = new string(pieces[i].TakeWhile(char.IsAsciiDigit).ToArray());
            result[i] = long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;
        }

        return result;
    }

    private static bool Registry(DetectionRule rule, IDetectionProbe probe)
    {
        var hive = rule.Hive ?? "HKLM";
        var view = rule.View ?? "default";
        var key = rule.Key ?? "";
        if (string.IsNullOrEmpty(rule.Value))
        {
            return probe.RegistryKeyExists(hive, view, key);
        }

        var value = probe.RegistryValue(hive, view, key, rule.Value);
        if (value is null)
        {
            return false;
        }

        var data = rule.Data ?? "";
        return rule.Op switch
        {
            "versionAtLeast" => value.Length > 0 && VersionAtLeast(value, data),
            "stringEquals" => string.Equals(value, data, StringComparison.OrdinalIgnoreCase),
            "dwordEquals" => long.TryParse(value, out var v) && long.TryParse(data, out var d) && v == d,
            "dwordAtLeast" => long.TryParse(value, out var v2) && long.TryParse(data, out var d2) && v2 >= d2,
            _ => true,
        };
    }
}
