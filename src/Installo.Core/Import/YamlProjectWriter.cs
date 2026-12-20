using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Installo.Core.Model;

namespace Installo.Core.Import;

/// <summary>Comments the writer adds to the YAML: a header, text above a section, and text above single entries.</summary>
public sealed class YamlNotes
{
    /// <summary>Comment lines at the top of the file (without the leading <c>#</c>).</summary>
    public List<string> Header { get; } = [];

    /// <summary>Comment lines above a top-level key such as <c>files</c> (without the leading <c>#</c>).</summary>
    public Dictionary<string, List<string>> Sections { get; } = new(StringComparer.Ordinal);

    /// <summary>Comment lines above one entry of a list, keyed by the model object (reference equality).</summary>
    public Dictionary<object, List<string>> Entries { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>Adds a comment line above a top-level key.</summary>
    public void Section(string key, string line)
    {
        if (!Sections.TryGetValue(key, out var list))
        {
            Sections[key] = list = [];
        }

        list.Add(line);
    }

    /// <summary>Adds a comment line above a list entry.</summary>
    public void Entry(object entry, string line)
    {
        if (!Entries.TryGetValue(entry, out var list))
        {
            Entries[entry] = list = [];
        }

        list.Add(line);
    }
}

/// <summary>
/// Writes an <see cref="InstalloProject"/> as readable, deterministic installo.yaml text. Sections that hold defaults are left out.
/// Detection rules of custom prerequisites are not written (the importers never create them).
/// </summary>
public static partial class YamlProjectWriter
{
    /// <summary>Renders the project. Output uses LF line ends and always ends with a newline.</summary>
    /// <param name="project">The project to write.</param>
    /// <param name="notes">Optional comments.</param>
    public static string Write(InstalloProject project, YamlNotes? notes = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        notes ??= new YamlNotes();
        var w = new Writer(notes);
        foreach (var line in notes.Header)
        {
            w.Comment(0, line);
        }

        w.Line(0, "schemaVersion: " + project.SchemaVersion.ToString(CultureInfo.InvariantCulture));
        WriteProduct(w, project);
        w.Blank();
        w.Line(0, "platform: " + Name(project.Platform));
        w.Line(0, "scope: " + Name(project.Scope));
        w.Section("installDir");
        w.Line(0, "installDir: " + Scalar(project.InstallDir));

        WriteFeatures(w, project);
        WriteFiles(w, project);
        WriteList(w, "shortcuts", project.Shortcuts, WriteShortcut);
        WriteList(w, "registry", project.Registry, WriteRegistry);
        WriteList(w, "environment", project.Environment, (x, e) => WriteEnvironment(x, e, project.Scope));
        WriteList(w, "services", project.Services, WriteService);
        WriteList(w, "scripts", project.Scripts, WriteScript);
        WriteRequirements(w, project.Requirements);
        WriteList(w, "drivers", project.Drivers, WriteDriver);
        WriteList(w, "firewall", project.Firewall, WriteFirewall);
        WriteList(w, "urlReservations", project.UrlReservations, WriteUrlReservation);
        WriteList(w, "scheduledTasks", project.ScheduledTasks, WriteScheduledTask);
        WriteList(w, "configEdits", project.ConfigEdits, WriteConfigEdit);
        WriteList(w, "permissions", project.Permissions, WritePermission);
        WriteProperties(w, project);
        WriteUi(w, project);
        WritePrerequisites(w, project);
        WriteUpgrade(w, project);
        return w.ToString();
    }

    private static void WriteProduct(Writer w, InstalloProject p)
    {
        var info = p.Product;
        w.Blank();
        w.Section("product");
        w.Line(0, "product:");
        w.Line(1, "name: " + Scalar(info.Name));
        w.Line(1, "manufacturer: " + Scalar(info.Manufacturer));
        w.Line(1, "version: " + Scalar(info.VersionFromAssembly ? Installo.Core.Parsing.ProjectParser.FromAssembly : info.Version.ToString()));
        w.Line(1, "upgradeCode: " + info.UpgradeCode.ToString("D").ToUpperInvariant());
        Optional(w, 1, "description", info.Description);
        Optional(w, 1, "icon", info.Icon);
        Optional(w, 1, "license", info.License);
        Optional(w, 1, "helpUrl", info.HelpUrl);
        Optional(w, 1, "supportUrl", info.SupportUrl);
        if (info.Language != 1033)
        {
            w.Line(1, "language: " + info.Language.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static void WriteFeatures(Writer w, InstalloProject p)
    {
        if (p.Features is [{ Id: FeatureSpec.ImplicitId }])
        {
            return;
        }

        WriteList(w, "features", p.Features, (x, f) =>
        {
            x.Item("id: " + Scalar(f.Id));
            x.Line(2, "title: " + Scalar(f.Title));
            Optional(x, 2, "description", f.Description);
            if (!f.Default)
            {
                x.Line(2, "default: false");
            }

            if (f.Required)
            {
                x.Line(2, "required: true");
            }
        });
    }

    private static void WriteFiles(Writer w, InstalloProject p)
    {
        WriteList(w, "files", p.Files, (x, f) =>
        {
            x.Item("source: " + Scalar(f.Source));
            if (f.Target.Length > 0)
            {
                x.Line(2, "target: " + Scalar(f.Target));
            }

            if (f.Exclude.Count > 0)
            {
                x.Line(2, "exclude: " + Flow(f.Exclude));
            }

            Optional(x, 2, "feature", f.Feature);
        });
    }

    private static void WriteShortcut(Writer w, ShortcutSpec s)
    {
        w.Item("name: " + Scalar(s.Name));
        w.Line(2, "target: " + Scalar(s.Target));
        w.Line(2, "location: " + Name(s.Location));
        Optional(w, 2, "arguments", s.Arguments);
        Optional(w, 2, "description", s.Description);
        Optional(w, 2, "icon", s.Icon);
        Optional(w, 2, "workingDirectory", s.WorkingDirectory);
    }

    private static void WriteRegistry(Writer w, RegistrySpec r)
    {
        w.Item("root: " + Name(r.Root).ToUpperInvariant());
        w.Line(2, "key: " + Scalar(r.Key));
        Optional(w, 2, "name", r.Name);
        w.Line(2, "value: " + Scalar(r.Value));
        if (r.Type != RegistryValueType.String)
        {
            w.Line(2, "type: " + Name(r.Type));
        }

        Optional(w, 2, "feature", r.Feature);
    }

    private static void WriteEnvironment(Writer w, EnvironmentSpec e, InstallScope scope)
    {
        w.Item("name: " + Scalar(e.Name));
        w.Line(2, "value: " + Scalar(e.Value));
        w.Line(2, "action: " + Name(e.Action));
        if (e.System != (scope != InstallScope.PerUser))
        {
            w.Line(2, "system: " + (e.System ? "true" : "false"));
        }
    }

    private static void WriteService(Writer w, ServiceSpec s)
    {
        w.Item("name: " + Scalar(s.Name));
        Optional(w, 2, "displayName", s.DisplayName);
        Optional(w, 2, "description", s.Description);
        w.Line(2, "executable: " + Scalar(s.Executable));
        Optional(w, 2, "arguments", s.Arguments);
        w.Line(2, "account: " + Scalar(s.Account));
        Optional(w, 2, "password", s.Password);
        w.Line(2, "start: " + Name(s.Start));
        if (s.Dependencies.Count > 0)
        {
            w.Line(2, "dependencies: " + Flow(s.Dependencies));
        }
    }

    private static void WriteScript(Writer w, ScriptSpec s)
    {
        w.Item("run: " + Scalar(s.Run));
        Optional(w, 2, "arguments", s.Arguments);
        if (s.When.Count != 1 || s.When[0] != ScriptPhase.Install)
        {
            w.Line(2, "when: " + (s.When.Count == 1 ? Name(s.When[0]) : Flow(s.When.Select(Name))));
        }

        if (s.IgnoreExitCode)
        {
            w.Line(2, "ignoreExitCode: true");
        }

        if (s.Impersonate)
        {
            w.Line(2, "impersonate: true");
        }

        if (s.DuringUpgrade)
        {
            w.Line(2, "duringUpgrade: true");
        }

        Optional(w, 2, "condition", s.Condition);
        Optional(w, 2, "rollback", s.Rollback);
        Optional(w, 2, "rollbackArguments", s.RollbackArguments);
        Optional(w, 2, "feature", s.Feature);
    }

    private static void WriteFirewall(Writer w, FirewallSpec f)
    {
        w.Item("name: " + Scalar(f.Name));
        Optional(w, 2, "program", f.Program);
        Optional(w, 2, "port", f.Port);
        w.Line(2, "protocol: " + f.Protocol);
        w.Line(2, "direction: " + f.Direction);
        w.Line(2, "profiles: " + Scalar(f.Profiles));
        Optional(w, 2, "remoteAddresses", f.RemoteAddresses);
        Optional(w, 2, "feature", f.Feature);
        Optional(w, 2, "action", f.Action == "allow" ? null : f.Action);
        Optional(w, 2, "icmpTypes", f.IcmpTypes);
        Optional(w, 2, "service", f.Service);
        Optional(w, 2, "localAddresses", f.LocalAddresses);
        Optional(w, 2, "interfaceTypes", f.InterfaceTypes == "all" ? null : f.InterfaceTypes);
        if (f.EdgeTraversal)
        {
            w.Line(2, "edgeTraversal: true");
        }
    }

    private static void WriteUrlReservation(Writer w, UrlReservationSpec u)
    {
        w.Item("url: " + Scalar(u.Url));
        Optional(w, 2, "account", u.Account);
    }

    private static void WriteScheduledTask(Writer w, ScheduledTaskModel t)
    {
        w.Item("path: " + Scalar(t.Path));
        w.Line(2, "definition: " + Scalar(t.Definition));
    }

    private static void WriteConfigEdit(Writer w, ConfigEditSpec c)
    {
        w.Item("file: " + Scalar(c.File));
        w.Line(2, "format: " + Name(c.Format));
        w.Line(2, "path: " + Scalar(c.Path));
        if (c.Action != "remove")
        {
            w.Line(2, "value: " + Scalar(c.Value));
        }

        if (c.Format == ConfigFormat.Json && c.Type != "string")
        {
            w.Line(2, "type: " + c.Type);
        }

        if (c.Action != "set")
        {
            w.Line(2, "action: " + c.Action);
        }

        if (c.Namespaces is { Count: > 0 })
        {
            w.Line(2, "namespaces:");
            foreach (var (prefix, uri) in c.Namespaces)
            {
                w.Line(3, $"{prefix}: {Scalar(uri)}");
            }
        }
    }

    private static void WritePermission(Writer w, PermissionSpec p)
    {
        var key = p.Target switch { PermissionTarget.Registry => "registry", PermissionTarget.Service => "service", _ => "path" };
        w.Item($"{key}: {Scalar(p.Name)}");
        if (p.Sddl is not null)
        {
            w.Line(2, "sddl: " + Scalar(p.Sddl));
            return;
        }

        w.Line(2, "grant:");
        foreach (var (account, rights) in p.Grants)
        {
            w.Line(3, $"{Scalar(account)}: " + (rights.Count == 1 ? Scalar(rights[0]) : Flow(rights)));
        }
    }

    private static void WriteProperties(Writer w, InstalloProject p)
    {
        if (p.Properties.Count == 0)
        {
            return;
        }

        w.Blank();
        w.Section("properties");
        w.Line(0, "properties:");
        foreach (var (name, value) in p.Properties.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            w.Line(1, $"{Scalar(name)}: {Scalar(value)}");
        }
    }

    private static void WriteUi(Writer w, InstalloProject p)
    {
        if (p.Ui == UiSpec.Default)
        {
            return;
        }

        w.Blank();
        w.Section("ui");
        w.Line(0, "ui:");
        w.Line(1, "style: " + Name(p.Ui.Style));
        Optional(w, 1, "logo", p.Ui.Logo);
        Optional(w, 1, "launchAfterInstall", p.Ui.LaunchAfterInstall);
    }

    private static void WritePrerequisites(Writer w, InstalloProject p)
    {
        WriteList(w, "prerequisites", p.Prerequisites, (x, q) =>
        {
            if (!q.IsCustom)
            {
                if (q.Optional)
                {
                    x.Item("id: " + Scalar(q.Id));
                    x.Line(2, "optional: true");
                }
                else
                {
                    x.Item(Scalar(q.Id));
                }

                return;
            }

            x.Item("name: " + Scalar(q.Name!));
            Optional(x, 2, "source", q.Source);
            Optional(x, 2, "url", q.Url);
            Optional(x, 2, "sha256", q.Sha256);
            Optional(x, 2, "type", q.Type);
            Optional(x, 2, "driver", q.Driver);
            Optional(x, 2, "arguments", q.Arguments);
            if (q.SuccessCodes.Count > 0)
            {
                x.Line(2, "successCodes: " + Flow(q.SuccessCodes.Select(c => c.ToString(CultureInfo.InvariantCulture)).ToList()));
            }

            if (q.RebootCodes.Count > 0)
            {
                x.Line(2, "rebootCodes: " + Flow(q.RebootCodes.Select(c => c.ToString(CultureInfo.InvariantCulture)).ToList()));
            }

            if (q.Optional)
            {
                x.Line(2, "optional: true");
            }

            if (!q.RequiresAdmin)
            {
                x.Line(2, "requiresAdmin: false");
            }
        });
        if (p.Prerequisites.Count > 0 && (p.Bundle.Enabled || p.Bundle.Offline || p.Bundle.FileName is not null))
        {
            w.Section("bundle");
            w.Line(0, "bundle:");
            w.Line(1, "enabled: true");
            if (p.Bundle.Offline)
            {
                w.Line(1, "offline: true");
            }

            Optional(w, 1, "fileName", p.Bundle.FileName);
        }
    }

    private static void WriteUpgrade(Writer w, InstalloProject p)
    {
        if (!p.Upgrade.AllowDowngrade && !p.Upgrade.AllowSameVersionUpgrade && p.Upgrade.Replace == UpgradeReplace.All)
        {
            return;
        }

        w.Blank();
        w.Section("upgrade");
        w.Line(0, "upgrade:");
        if (p.Upgrade.AllowDowngrade)
        {
            w.Line(1, "allowDowngrade: true");
        }

        if (p.Upgrade.AllowSameVersionUpgrade)
        {
            w.Line(1, "allowSameVersionUpgrade: true");
        }

        if (p.Upgrade.Replace == UpgradeReplace.Changed)
        {
            w.Line(1, "replace: changed");
        }
    }

    private static void WriteList<T>(Writer w, string key, IReadOnlyList<T> items, Action<Writer, T> write) where T : notnull
    {
        if (items.Count == 0)
        {
            return;
        }

        w.Blank();
        w.Section(key);
        w.Line(0, key + ":");
        foreach (var item in items)
        {
            w.BeginEntry(item);
            write(w, item);
        }
    }

    private static void Optional(Writer w, int level, string key, string? value)
    {
        if (value is not null)
        {
            w.Line(level, $"{key}: {Scalar(value)}");
        }
    }

    private static string Name<T>(T value) where T : struct, Enum
    {
        var text = value.ToString();
        return char.ToLowerInvariant(text[0]) + text[1..];
    }

    private static string Flow(IEnumerable<string> items) => "[" + string.Join(", ", items.Select(Scalar)) + "]";

    private static readonly Regex NumberLike = NumberLikePattern();

    [GeneratedRegex(@"^[-+]?(\d[\d_]*(\.\d*)?|\.\d+)([eE][-+]?\d+)?$|^0x[0-9a-fA-F]+$|^0o[0-7]+$|^[-+]?\.(inf|Inf|INF)$|^\.(nan|NaN|NAN)$")]
    private static partial Regex NumberLikePattern();

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "true", "false", "null", "~", "yes", "no", "on", "off", "y", "n",
    };

    /// <summary>Formats a value as a YAML scalar: plain when that is safe, otherwise double-quoted.</summary>
    internal static string Scalar(string value)
    {
        if (value.Length == 0)
        {
            return "\"\"";
        }

        if (NeedsQuotes(value))
        {
            return Quote(value);
        }

        return value;
    }

    private static bool NeedsQuotes(string v)
    {
        if (char.IsWhiteSpace(v[0]) || char.IsWhiteSpace(v[^1]) || Reserved.Contains(v) || NumberLike.IsMatch(v))
        {
            return true;
        }

        if ("-?:,[]{}#&*!|>'\"%@`".Contains(v[0]))
        {
            return true;
        }

        if (v.Contains(": ", StringComparison.Ordinal) || v.Contains(" #", StringComparison.Ordinal) || v.EndsWith(':'))
        {
            return true;
        }

        return v.Any(c => char.IsControl(c) || c == '\u2028' || c == '\u2029');
    }

    private static string Quote(string v)
    {
        var sb = new StringBuilder("\"");
        foreach (var c in v)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (char.IsControl(c))
                    {
                        sb.Append("\\x").Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        return sb.Append('"').ToString();
    }

    private sealed class Writer(YamlNotes notes)
    {
        private readonly StringBuilder _sb = new();
        private object? _entry;

        public void Blank() => _sb.Append('\n');

        public void Comment(int level, string text) =>
            _sb.Append(new string(' ', level * 2)).Append(text.Length == 0 ? "#" : "# " + text).Append('\n');

        public void Section(string key)
        {
            if (notes.Sections.TryGetValue(key, out var lines))
            {
                foreach (var line in lines)
                {
                    Comment(0, line);
                }
            }
        }

        public void BeginEntry(object entry)
        {
            _entry = entry;
        }

        /// <summary>Writes the first line of a list entry (<c>- key: value</c>), preceded by the entry comments.</summary>
        public void Item(string firstLine)
        {
            if (_entry is not null && notes.Entries.TryGetValue(_entry, out var lines))
            {
                foreach (var line in lines)
                {
                    Comment(1, line);
                }
            }

            _sb.Append("  - ").Append(firstLine).Append('\n');
        }

        public void Line(int level, string text)
        {
            _sb.Append(new string(' ', level * 2)).Append(text).Append('\n');
        }

        public override string ToString() => _sb.ToString();
    }
}
