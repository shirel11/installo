using System.Globalization;
using Installo.Core.Model;

namespace Installo.Core.Import;

// 'requirements' and 'drivers' sections, and the rollback keys of a script.
public static partial class YamlProjectWriter
{
    private static void WriteRequirements(Writer w, RequirementsSpec r)
    {
        if (r.IsEmpty)
        {
            return;
        }

        w.Blank();
        w.Section("requirements");
        w.Line(0, "requirements:");
        if (r.Windows is { } windows)
        {
            w.Line(1, "windows: " + Scalar(windows.Text));
        }

        if (r.Architecture is { } architecture)
        {
            w.Line(1, "architecture: " + Name(architecture));
        }

        if (r.Admin)
        {
            w.Line(1, "admin: true");
        }

        if (r.MemoryMb is { } memory)
        {
            w.Line(1, "memoryMb: " + memory.ToString(CultureInfo.InvariantCulture));
        }

        if (r.Installed.Count > 0)
        {
            w.Line(1, "installed:");
            foreach (var item in r.Installed)
            {
                w.Line(2, "- name: " + Scalar(item.Name));
                w.Line(3, $"{Name(item.Source)}: " + Scalar(item.Location));
                Optional(w, 3, "minVersion", item.MinVersion);
                if (!item.Present)
                {
                    w.Line(3, "present: false");
                }

                Optional(w, 3, "message", item.Message);
            }
        }

        if (r.Custom.Count > 0)
        {
            w.Line(1, "custom:");
            foreach (var item in r.Custom)
            {
                w.Line(2, "- condition: " + Scalar(item.Condition));
                Optional(w, 3, "message", item.Message);
            }
        }
    }

    private static void WriteDriver(Writer w, DriverSpec d)
    {
        w.Item("inf: " + Scalar(d.Inf));
        Optional(w, 2, "feature", d.Feature);
    }
}
