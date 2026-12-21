using Installo.Core.Bundle;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Readers for the bootstrapper sections: prerequisites and bundle.
public static partial class ProjectParser
{
    // Each item is an id ("dotnet-desktop-10") or a mapping { id, optional }.
    private static List<PrerequisiteSpec> ReadPrerequisites(ParseContext ctx, YamlSequenceNode? seq)
    {
        var result = new List<PrerequisiteSpec>();
        if (seq is null)
        {
            return result;
        }

        var catalog = PrerequisiteCatalog.Default;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in seq.Children)
        {
            string? id;
            var optional = false;
            var verifyAfterReboot = false;
            YamlNode idNode = item;
            if (item is YamlScalarNode scalar)
            {
                id = scalar.Value;
            }
            else if (item is YamlMappingNode node)
            {
                if (node.Children.Keys.OfType<YamlScalarNode>().Any(k => k.Value is "name" or "source" or "url" or "driver"))
                {
                    var custom = ReadCustomPrerequisite(ctx, node);
                    if (custom is not null)
                    {
                        if (seen.Add(custom.Id))
                        {
                            result.Add(custom);
                        }
                        else
                        {
                            ctx.Error(ParseCodes.DuplicatePrerequisite, $"The prerequisite '{custom.Name}' is listed more than once.", node);
                        }
                    }

                    continue;
                }

                var map = new MapReader(ctx, node, "prerequisites[]", "id", "optional", "verifyAfterReboot");
                id = map.String("id", required: true);
                optional = map.Bool("optional", false);
                verifyAfterReboot = map.Bool("verifyAfterReboot", false);
                idNode = map.Get("id") ?? node;
            }
            else
            {
                ctx.Error(ParseCodes.WrongType, "Each prerequisite must be an id (for example dotnet-desktop-10) or a mapping with 'id' and 'optional' (or a custom entry with 'name' and 'source', 'url' or 'driver').", item);
                continue;
            }

            if (string.IsNullOrWhiteSpace(id))
            {
                if (item is YamlScalarNode)
                {
                    ctx.Error(ParseCodes.MissingField, "A prerequisite id must not be empty.", item);
                }

                continue;
            }

            var entry = catalog.Find(id.Trim());
            if (entry is null)
            {
                var hint = EditDistance.Closest(id.Trim(), catalog.AllIds);
                var suggestion = hint is null ? "" : $" Did you mean '{hint}'?";
                ctx.Error(ParseCodes.UnknownPrerequisite,
                    $"Unknown prerequisite '{id}'.{suggestion} Valid ids: {string.Join(", ", catalog.Entries.Select(e => e.Id))}.", idNode);
                continue;
            }

            if (!seen.Add(entry.Id))
            {
                ctx.Error(ParseCodes.DuplicatePrerequisite, $"The prerequisite '{entry.Id}' is listed more than once.", idNode);
                continue;
            }

            result.Add(new PrerequisiteSpec(entry.Id, optional) { VerifyAfterReboot = verifyAfterReboot });
        }

        return result;
    }

    private static BundleSpec ReadBundle(ParseContext ctx, YamlMappingNode? node, int prerequisiteCount)
    {
        if (node is null)
        {
            return new BundleSpec();
        }

        var map = new MapReader(ctx, node, "bundle", "enabled", "offline", "fileName", "accent", "chain", "upgradeCode");
        var offline = map.Bool("offline", false);
        var fileName = map.String("fileName");
        if (fileName is not null
            && (fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || !fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
        {
            ctx.Error(ParseCodes.InvalidBundleFileName,
                $"Invalid 'bundle.fileName' '{fileName}'. Use a plain file name ending in .exe, for example MyApp-setup.exe.", map.Get("fileName")!);
            fileName = null;
        }

        var accent = map.String("accent");
        if (accent is not null && !System.Text.RegularExpressions.Regex.IsMatch(accent, "^#[0-9A-Fa-f]{6}$"))
        {
            ctx.Error(ParseCodes.InvalidBundleAccent,
                $"Invalid 'bundle.accent' '{accent}'. Use a color as #RRGGBB, for example #0067C0.", map.Get("accent")!);
            accent = null;
        }

        var chain = ReadChain(ctx, map.Seq("chain"));
        Guid? upgradeCode = null;
        if (map.String("upgradeCode") is { } code)
        {
            if (Guid.TryParse(code, out var g) && g != Guid.Empty)
            {
                upgradeCode = g;
            }
            else
            {
                ctx.Error(ParseCodes.InvalidChainPackage, $"'bundle.upgradeCode' must be a GUID, got '{code}'.", map.Get("upgradeCode")!);
            }
        }

        if (prerequisiteCount == 0 && chain.Count == 0)
        {
            ctx.Warning(ParseCodes.BundleWithoutPrerequisites,
                "The 'bundle' section has no effect because there are no 'prerequisites' and no 'chain'. A setup.exe is only built when prerequisites or a chain exist and bundle.enabled is true.", node);
        }

        // Explicit enabled wins; a bundle section that tunes the setup.exe (offline, fileName, accent) also asks for it.
        var enabled = map.Get("enabled") is not null ? map.Bool("enabled", false) : offline || fileName is not null || accent is not null || chain.Count > 0;
        return new BundleSpec(offline, fileName, accent, enabled) { Chain = chain, UpgradeCode = upgradeCode };
    }
}
