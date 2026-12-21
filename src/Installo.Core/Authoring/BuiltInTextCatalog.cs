using Installo.Core.Build.Ui;

namespace Installo.Core.Authoring;

/// <summary>One built-in installer text: its key (the key of <c>ui.strings</c>), the screen it belongs to and its shipped text per language.</summary>
/// <param name="Key">Key as written under <c>ui.strings.&lt;culture&gt;</c>, for example <c>Eui.WelcomeTitle</c>.</param>
/// <param name="Texts">Culture name to the shipped text (English where a language has no own text).</param>
public sealed record BuiltInText(string Key, IReadOnlyDictionary<string, string> Texts);

/// <summary>The built-in texts of one screen (or kind of text).</summary>
/// <param name="Id">Stable id, for example <c>welcome</c>.</param>
/// <param name="Texts">Its texts.</param>
public sealed record BuiltInTextGroup(string Id, IReadOnlyList<BuiltInText> Texts);

/// <summary>
/// Lists every built-in installer text grouped by screen, with the shipped value per language, for the Studio's Translations page.
/// An edit of one of these texts is stored in the project as <c>ui.strings.&lt;culture&gt;.&lt;Key&gt;</c>, which the build and the preview already apply.
/// </summary>
public static class BuiltInTextCatalog
{
    /// <summary>Group ids in display order.</summary>
    public static readonly IReadOnlyList<string> GroupOrder =
    [
        "buttons", "welcome", "license", "folder", "features", "ready", "maintenance", "progress", "done", "error", "filesInUse", "disk", "messages",
    ];

    /// <summary>Builds the catalog for the given cultures (every shipped language when null). Unknown cultures are skipped.</summary>
    public static IReadOnlyList<BuiltInTextGroup> Build(IEnumerable<string>? cultures = null)
    {
        var languages = cultures is null
            ? UiLanguages.All.ToList()
            : cultures.Select(UiLanguages.Find).OfType<UiLanguage>().DistinctBy(l => l.Culture).ToList();

        var groups = new Dictionary<string, List<BuiltInText>>(StringComparer.Ordinal);
        foreach (var key in UiStrings.Keys)
        {
            var texts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var language in languages)
            {
                texts[language.Culture] = UiStrings.Get(language.Lcid, key);
            }

            var id = GroupOf(key);
            if (!groups.TryGetValue(id, out var list))
            {
                groups[id] = list = [];
            }

            list.Add(new BuiltInText(key, texts));
        }

        return GroupOrder.Where(groups.ContainsKey).Select(id => new BuiltInTextGroup(id, groups[id])).ToList();
    }

    /// <summary>The screen group of a key. Unknown keys land in <c>messages</c>.</summary>
    public static string GroupOf(string key)
    {
        if (key.StartsWith(UiStrings.UiTextPrefix, StringComparison.Ordinal))
        {
            return key.Contains(".Volume", StringComparison.Ordinal) ? "disk" : "messages";
        }

        if (key.StartsWith(UiStrings.EmbeddedPagePrefix, StringComparison.Ordinal))
        {
            return key.StartsWith("EuiPage.Features", StringComparison.Ordinal) || key == "EuiPage.FeatureSpace" ? "features" : "messages";
        }

        var name = key.StartsWith(UiStrings.EmbeddedPrefix, StringComparison.Ordinal) ? key[UiStrings.EmbeddedPrefix.Length..] : key;
        return Rules.FirstOrDefault(r => r.Matches(name)).Group ?? "buttons";
    }

    private readonly record struct Rule(string Group, string[] Prefixes, string[] Exact)
    {
        public bool Matches(string name) => Exact.Contains(name, StringComparer.Ordinal) || Prefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal));
    }

    // First match wins. Anything that matches nothing (Back, Next, Cancel, Setup ...) is a button or shared caption.
    private static readonly Rule[] Rules =
    [
        new("welcome", ["Welcome", "Upgrade", "MaintWelcome", "Resume", "Prepare"], []),
        new("license", ["License"], []),
        new("folder", ["Folder", "InstallDir", "BrowseTitle", "BrowseDesc", "LookIn", "VerifyFolder"], ["Browse"]),
        new("features", ["Customize", "FeatureDesc", "LocationLabel"], []),
        new("ready", ["Ready", "VerifyReady", "VerifyRepair", "VerifyRemove"], []),
        new("maintenance", ["Maint", "ChangeDesc", "RepairDesc", "RemoveDesc"], []),
        new("progress", ["Progress"], []),
        new("done", ["Done", "ExitTitle", "ExitText", "ExitLaunch", "Launch"], []),
        new("error", ["Fail", "Fatal", "UserExit", "Cancelled", "CancelConfirm", "CancelText"], []),
        new("filesInUse", ["FilesInUse", "RmFilesInUse", "RMFilesInUse", "RMClose", "RMDontClose"], []),
        new("disk", ["OutOfDisk", "OutOfRbDisk", "DiskCost"], []),
    ];
}
