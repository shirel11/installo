using Installo.ManagedActions;

namespace Contoso.Setup.Actions;

/// <summary>Deferred actions: they run as LocalSystem in the install script and read their values from data.</summary>
public static class Marker
{
    /// <summary>Writes marker.txt into the install folder.</summary>
    public static ActionResult Write(Session session)
    {
        var folder = session.GetData("DIR") ?? throw new InvalidOperationException("data has no DIR");
        File.WriteAllText(Path.Combine(folder, "marker.txt"), $"written by C#, deferred={session.IsDeferred}, version={session.GetData("VERSION")}, probe={session.GetData("PROBE")}");
        session.Log($"marker.txt written to {folder}");
        return ActionResult.Success;
    }

    /// <summary>Deletes marker.txt again on uninstall, since Windows Installer did not install it.</summary>
    public static ActionResult Remove(Session session)
    {
        var file = Path.Combine(session.GetData("DIR") ?? throw new InvalidOperationException("data has no DIR"), "marker.txt");
        if (File.Exists(file))
        {
            File.Delete(file);
        }

        return ActionResult.Success;
    }
}

/// <summary>An immediate action: reads and sets properties while the installer prepares, changes nothing on the machine.</summary>
public static class Probe
{
    /// <summary>Sets MANAGED_PROBE, which the registry section writes.</summary>
    public static ActionResult Run(Session session)
    {
        session["MANAGED_PROBE"] = $"yes:{session["ProductName"]}";
        return ActionResult.Success;
    }
}
