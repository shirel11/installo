using System.Globalization;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Msi.Schema;
using Installo.Core.Parsing;

namespace Installo.Core.Build;

/// <summary>What the computer must have before the install starts (<c>requirements:</c> in the YAML file).</summary>
/// <remarks>
/// Every requirement is one LaunchCondition row with a message in the product language (English or Hebrew). The conditions use
/// <c>Installed OR (...)</c> so a product that is already installed can still be repaired and removed on a computer that no longer meets
/// them. The checks use standard properties: <c>VersionNT</c> and <c>WindowsBuild</c> (Windows), <c>VersionNT64</c> and the processor
/// environment variables (architecture), <c>Privileged</c>, <c>PhysicalMemory</c> (in MB). An <c>installed</c> entry is found by a search that
/// sets a secure public property <c>INSTALLO_REQ1</c>, <c>INSTALLO_REQ2</c>, ...: <c>registry</c> through RegLocator, <c>file</c> through
/// DrLocator and Signature (the file version is checked through <c>minVersion</c>), <c>product</c> through a detect-only Upgrade row (found by
/// FindRelatedProducts). AppSearch runs before LaunchConditions (sequence 50).
/// </remarks>
internal sealed partial class PackagePlanner
{
    private bool _requirementSearchNeeded;
    private bool _requirementRelatedNeeded;

    private void BuildRequirements()
    {
        var req = _project.Requirements;
        if (req.IsEmpty)
        {
            return;
        }

        var lcid = _project.Product.Language;
        var conditions = new HashSet<string>(StringComparer.Ordinal);

        if (req.Windows is { } windows)
        {
            var condition = $"VersionNT >= {windows.VersionNT}" + (windows.Build is { } build ? $" AND WindowsBuild >= {build}" : "");
            AddLaunchCondition(conditions, condition, RequirementStrings.Get(lcid, "Windows", RequirementStrings.WindowsName(lcid, windows)), "requirements.windows");
        }

        if (req.Architecture is { } architecture)
        {
            if ((architecture == Platform.X86 && Is64Bit) || (architecture == Platform.X64 && _project.Platform == Platform.Arm64))
            {
                Report(Severity.Error, RequirementCodes.ArchitectureConflict,
                    $"'requirements.architecture' is {PlatformText(architecture)}, but the package is built for {PlatformName} ('platform'): it could never be installed on such a computer. Change 'architecture' or 'platform'.");
            }
            else
            {
                var (condition, key) = architecture switch
                {
                    Platform.X64 => ("VersionNT64", "X64"),
                    Platform.Arm64 => ("%PROCESSOR_ARCHITECTURE=\"ARM64\" OR %PROCESSOR_ARCHITEW6432=\"ARM64\"", "Arm64"),
                    _ => ("NOT VersionNT64", "X86"),
                };
                AddLaunchCondition(conditions, condition, RequirementStrings.Get(lcid, key), "requirements.architecture");
            }
        }

        if (req.Admin)
        {
            AddLaunchCondition(conditions, "Privileged", RequirementStrings.Get(lcid, "Admin"), "requirements.admin");
        }

        if (req.MemoryMb is { } memory)
        {
            AddLaunchCondition(conditions, $"PhysicalMemory >= {memory.ToString(CultureInfo.InvariantCulture)}",
                RequirementStrings.Get(lcid, "Memory", memory.ToString(CultureInfo.InvariantCulture)), "requirements.memoryMb");
        }

        var number = 0;
        foreach (var item in req.Installed)
        {
            number++;
            _at = item;
            BuildInstalledRequirement(item, number, lcid, conditions);
        }

        foreach (var custom in req.Custom)
        {
            _at = custom;
            AddLaunchCondition(conditions, custom.Condition, custom.Message ?? RequirementStrings.Get(lcid, "Custom"), "requirements.custom");
        }

        _at = null;
    }

    private void BuildInstalledRequirement(InstalledRequirement item, int number, int lcid, HashSet<string> conditions)
    {
        var property = $"INSTALLO_REQ{number}";
        var id = $"InstalloReq{number}";
        var what = $"requirements.installed '{item.Name}'";

        switch (item.Source)
        {
            case RequirementSource.Registry:
                if (!ProjectParser.TrySplitRequirementRegistry(item.Location, out var root, out var key, out var valueName, out _))
                {
                    return;
                }

                var rootNumber = root switch { RegistryRoot.Hkcr => 0, RegistryRoot.Hkcu => 1, RegistryRoot.Hku => 3, _ => 2 };
                _rows.Add(MsiTables.RegLocator, id, rootNumber, key, valueName, 2 | (Is64Bit ? 16 : 0)); // 2: raw value, 16: 64-bit view
                _rows.Add(MsiTables.AppSearch, property, id);
                break;

            case RequirementSource.File:
                if (!ProjectParser.TrySplitRequirementFile(item.Location, out var folder, out var fileName, out _))
                {
                    return;
                }

                _rows.Add(MsiTables.Signature, id, SignatureFileName(fileName), item.MinVersion, null, null, null, null, null, null);
                _rows.Add(MsiTables.DrLocator, id, null, folder, null);
                _rows.Add(MsiTables.AppSearch, property, id);
                break;

            default:
                var code = DeterministicGuid.ToMsiString(Guid.Parse(item.Location));
                const int onlyDetect = 2, minInclusive = 256;
                _rows.Add(MsiTables.Upgrade, code, item.MinVersion ?? "0.0.0", null, null, onlyDetect | minInclusive, null, property); // ICE61: VersionMin or VersionMax must be set
                _requirementRelatedNeeded = true;
                break;
        }

        _secureProperties.Add(property);
        if (item.Source != RequirementSource.Product)
        {
            _requirementSearchNeeded = true;
            _rows.Ensure(MsiTables.Signature); // AppSearch fails with error 2228 when the Signature table is missing
        }

        string found;
        if (item.Source == RequirementSource.Registry && item.MinVersion is { } min)
        {
            found = item.Present ? $"{property} >= \"{min}\"" : $"NOT {property} OR {property} < \"{min}\"";
        }
        else
        {
            found = item.Present ? property : $"NOT {property}";
        }

        var name = Names.EscapeFormatted(item.Name);
        var message = item.Message
            ?? (item.Present
                ? item.MinVersion is { } shown ? RequirementStrings.Get(lcid, "PresentVersion", name, shown) : RequirementStrings.Get(lcid, "Present", name)
                : RequirementStrings.Get(lcid, "Absent", name));
        AddLaunchCondition(conditions, found, message, what);
    }

    private void AddLaunchCondition(HashSet<string> conditions, string condition, string message, string what)
    {
        var full = $"Installed OR ({condition})";
        if (full.Length > 255)
        {
            Report(Severity.Error, RequirementCodes.TooLong,
                $"The condition of {what} is {full.Length} characters; the LaunchCondition table allows 255. Shorten it ('Installed OR (...)' is added around it).");
            return;
        }

        if (message.Length > 255)
        {
            Report(Severity.Error, RequirementCodes.TooLong,
                $"The message of {what} is {message.Length} characters; the LaunchCondition table allows 255. Shorten 'message'.");
            return;
        }

        if (!conditions.Add(full))
        {
            Report(Severity.Error, RequirementCodes.Duplicate,
                $"{what} produces the same launch condition as another requirement ({full}). Remove the duplicate.");
            return;
        }

        _rows.Add(MsiTables.LaunchCondition, full, message);
    }

    private static string PlatformText(Platform platform) => platform switch { Platform.X64 => "x64", Platform.Arm64 => "arm64", _ => "x86" };

    /// <summary>Signature.FileName: the name alone when it is a valid 8.3 name, otherwise <c>SHORT~1.EXT|long name</c>.</summary>
    private static string SignatureFileName(string fileName)
    {
        var dot = fileName.LastIndexOf('.');
        var stem = dot < 0 ? fileName : fileName[..dot];
        var ext = dot < 0 ? "" : fileName[(dot + 1)..];
        if (stem.Length is > 0 and <= 8 && ext.Length <= 3 && !fileName.Contains(' ') && fileName.Count(c => c == '.') <= 1)
        {
            return fileName;
        }

        var shortStem = new string(stem.Where(char.IsAsciiLetterOrDigit).Take(6).ToArray()).ToUpperInvariant();
        shortStem = shortStem.Length == 0 ? "FILE" : shortStem;
        var shortExt = new string(ext.Where(char.IsAsciiLetterOrDigit).Take(3).ToArray()).ToUpperInvariant();
        return $"{shortStem}~1{(shortExt.Length == 0 ? "" : "." + shortExt)}|{fileName}";
    }
}
