namespace Installo.Core.Msi;

/// <summary>
/// The one lock for every call that starts a Windows Installer session in this process.
/// </summary>
/// <remarks>
/// Windows Installer runs one session per machine (a second one gets error 1618), and its UI level and external UI handler
/// are process-wide. With a lock per caller, an ICE run and a patch check could hold the installer in turn and starve each
/// other, and one could restore the UI settings under the other.
/// </remarks>
internal static class InstallerGate
{
    /// <summary>Held for the whole session, including setting and restoring the process-wide UI settings.</summary>
    internal static readonly object Sync = new();
}
