namespace Installo.Core.Analysis;

/// <summary>Plain-language explanation of a Windows Installer code.</summary>
/// <param name="Code">The numeric code.</param>
/// <param name="Title">Short name of the problem.</param>
/// <param name="Explanation">What it means.</param>
/// <param name="Fix">What to try.</param>
public sealed record ErrorExplanation(int Code, string Title, string Explanation, string Fix);

/// <summary>
/// Data table of well known Windows Installer codes. Process exit codes (for example 1603 =
/// ERROR_INSTALL_FAILURE) and message numbers inside the log (for example "Error 1603" = file in use)
/// share numbers but mean different things, so they are looked up separately. Message texts for the
/// 1xxx and 2xxx numbers come from Microsoft's "Windows Installer Error Messages" page.
/// </summary>
public static class MsiErrorCatalog
{
    private static readonly Dictionary<int, ErrorExplanation> ExitCodes = Build(
        E(1601, "Windows Installer service not available", "The Windows Installer service could not be accessed.", "Check that the 'Windows Installer' service exists and is not disabled (sc query msiserver), then run 'msiexec /unregister' and 'msiexec /regserver' as administrator."),
        E(1602, "Cancelled by the user", "The user cancelled the installation.", "Run the installation again."),
        E(1603, "Fatal error during installation", "Generic failure. The real cause is the action that failed, see the failing action and the error near it.", "Look at the failing action and the error lines just before 'Return value 3' in the log."),
        E(1605, "Product not installed", "The operation targets a product that is not installed.", "Check the product code. Nothing to uninstall or repair."),
        E(1612, "Install source not available", "The original installation source is not reachable.", "Make the original MSI or network share available, or reinstall from a fresh copy."),
        E(1618, "Another installation is in progress", "Another Windows Installer operation (or Windows Update) holds the installer mutex.", "Wait for the other installation to finish or restart the machine, then retry. Check msiexec.exe in Task Manager."),
        E(1619, "Package could not be opened", "The MSI file is missing, unreachable or corrupt.", "Check the path and permissions, copy the file locally and retry."),
        E(1620, "Package is invalid", "The file is not a valid Windows Installer package.", "Download or rebuild the MSI. Run 'installo validate'."),
        E(1624, "Transform failed", "Applying a transform (.mst) failed.", "Check that the transform matches this MSI version."),
        E(1625, "Blocked by policy", "System policy prohibits this installation.", "Ask the administrator to review the Windows Installer / AppLocker policy."),
        E(1633, "Unsupported platform", "The package does not support this processor architecture.", "Use the x86 or x64 package that matches the machine."),
        E(1638, "Another version is installed", "A different version of this product (same product code) is already installed.", "Uninstall it first, or build the new version with a new ProductCode and a proper upgrade (same UpgradeCode, higher version)."),
        E(1639, "Invalid command line", "The msiexec command line is not valid.", "Check the syntax of properties and switches."),
        E(1641, "Success, restart initiated", "The installation succeeded and the installer started a restart.", "No action needed. Plan for the restart."),
        E(3010, "Success, restart required", "The installation succeeded but a restart is required to finish.", "Restart the machine. Not a failure."));

    private static readonly Dictionary<int, ErrorExplanation> Messages = Build(
        E(1303, "Insufficient privileges for a folder", "The installer cannot access a directory.", "Run elevated or fix the folder ACL for SYSTEM and the installing user."),
        E(1306, "File in use", "A file to replace is in use by another application.", "Close the application, or use /norestart with Restart Manager so a restart replaces the file."),
        E(1310, "Cannot create destination file", "Writing a file failed. The system error code in the message says why (often 5 = access denied, 32 = sharing violation).", "Close programs using the file, check antivirus and the folder permissions."),
        E(1311, "Source cabinet not found", "A cabinet (.cab) next to the MSI is missing.", "Keep all cabinets in the same folder as the MSI, or embed them."),
        E(1316, "Network error reading a file", "A network error occurred reading a file, often the original MSI when the cached copy or the source is gone.", "Make the original source available, or reinstall from a local copy."),
        E(1325, "Invalid short file name", "A file or folder name is not a valid short (8.3) name.", "Fix the name in the package (Directory or File table)."),
        E(1335, "Cabinet corrupt", "A required cabinet is corrupt, often from a bad download or network copy.", "Copy the installer again and compare file hashes."),
        E(1402, "Cannot open registry key", "Opening a registry key failed. The system error says why (5 = access denied).", "Run elevated or fix registry permissions for the key."),
        E(1406, "Cannot write registry value", "Writing a registry value failed (often access denied).", "Run elevated or fix registry permissions. Check policy tools that lock the key."),
        E(1708, "Installation failed", "Generic failure message, always accompanied by a more specific error.", "Find the first 'Error' line in the log before this one."),
        E(1719, "Windows Installer service not accessible", "The Windows Installer service cannot be reached or is not registered.", "Run 'msiexec /unregister' then 'msiexec /regserver' as administrator and check the service is not disabled."),
        E(1721, "Custom action program could not run", "A program run as a custom action could not be started.", "Check that the executable exists at the shown location and can run as the installing account."),
        E(1722, "Custom action failed", "A program run as part of the setup did not finish as expected (non-zero exit code).", "Run the named custom action's program manually with the same arguments. Check its log and the 'returned actual error code' line."),
        E(1723, "Custom action DLL could not run", "A DLL custom action could not be loaded or its entry point is missing.", "Check the DLL's bitness (x86 vs x64), dependencies (VC++ runtime) and entry point name."),
        E(1730, "Administrator required to remove", "Only an administrator can remove this product (installed per machine).", "Uninstall from an elevated prompt."),
        E(1920, "Service failed to start", "A service installed by the package did not start.", "Check the service account rights ('Log on as a service'), the executable path, missing dependencies, and the Windows Event Log (System/Application) for the real reason."),
        E(1923, "Service could not be installed", "Creating the service failed.", "Run elevated; check the service account, that the name is not already used, and its dependencies."),
        E(1925, "Administrator required", "You do not have sufficient privileges to install for all users.", "Run elevated or use a per-user package."),
        E(1935, "Assembly installation error", "Installing an assembly (.NET or Win32) failed. The HRESULT in the message is the cause.", "Check the HRESULT, repair the .NET Framework / VC++ runtime, and make sure the assembly is intact."),
        E(1601, "Out of disk space", "The volume does not have enough free space.", "Free disk space on the shown volume and retry."),
        E(1603, "File held in use", "A file is held by a running process (message text shows the process).", "Close the process shown or let Restart Manager restart it."),
        E(2203, "Cannot open database file", "The MSI (or the cached copy) cannot be opened (when the file is inprogressinstallinfo.ipi this is a harmless note: the installer looked for an earlier interrupted install and found none). The system error says why (3 = path not found, 5 = access denied).", "Check the path and permissions. For a missing cached package in C:\\Windows\\Installer use 'installo doctor'."),
        E(2205, "Table does not exist", "Normally harmless: Windows Installer probes optional tables (such as Error) that the package does not have.", "Ignore unless this is the only clue near the failure."),
        E(2219, "Invalid Installer database format", "The MSI file is corrupt or not an MSI.", "Rebuild or download the file again."),
        E(2228, "Unknown table in SQL query", "Normally harmless: an optional table (such as Error) is missing in the package.", "Ignore unless it appears right at the failure."),
        E(2262, "Stream does not exist", "Normally harmless: an optional stream is absent from the package.", "Ignore unless it appears right at the failure."),
        E(2330, "Cannot read file attributes", "GetFileAttributes failed for a file.", "Check that the path exists and is accessible."),
        E(2350, "Cabinet extraction (FDI) error", "Extracting files from a cabinet failed.", "Verify the MSI and cab are intact and the disk has space."),
        E(2352, "Cabinet server could not be initialized", "CABINET.DLL may be missing or damaged.", "Run 'sfc /scannow'."),
        E(2355, "Corrupt cabinet", "A cabinet inside or beside the MSI is corrupt.", "Rebuild the package or download it again."),
        E(2356, "Cabinet stream not found", "The embedded cabinet stream named in the MSI is missing.", "Rebuild the package; check the Media table and cab names."),
        E(2502, "InstallFinalize called with no install in progress", "Internal state error, commonly seen when the temp folder or the Windows Installer service cannot be used by the account.", "Check permissions on %TEMP% and C:\\Windows\\Installer, restart the Windows Installer service and retry."),
        E(2503, "RunScript called when not marked in progress", "Internal state error, same typical cause as 2502.", "Check permissions on %TEMP% and C:\\Windows\\Installer, restart the Windows Installer service and retry."),
        E(2701, "Feature tree too deep", "A feature is nested deeper than 16 levels.", "Flatten the feature tree."),
        E(2702, "Feature references missing parent", "A Feature record references a parent that does not exist.", "Fix the Feature_Parent value."),
        E(2727, "Directory entry missing", "A Directory table entry referenced does not exist.", "Fix the Directory table in the package."),
        E(2729, "Install engine not initialized", "The install engine was used before initialization.", "Restart the Windows Installer service and retry."),
        E(2736, "Custom action temp file could not be created", "Generating the temp file for a DLL custom action failed.", "Check %TEMP% permissions, free space and antivirus."),
        E(2755, "Server returned unexpected error", "The Windows Installer service returned an error while installing the package. The number in the message is a Win32 error.", "Look up the Win32 error. Commonly 5 (access denied) or 110 (cannot open file)."),
        E(2765, "Assembly name missing", "An assembly component has no row in the AssemblyName table.", "Fix the package."),
        E(2896, "Executing action failed", "The named action failed.", "Look at the action named in the message."),
        E(2902, "Operation called out of sequence", "Sequence tables are authored wrongly (often assembly installation).", "Review the InstallExecuteSequence."),
        E(2906, "Missing header in script file", "The execution script is damaged.", "Retry; check disk space and antivirus."),
        E(2920, "Source directory not specified for file", "A file has no resolvable source directory.", "Fix the package's Directory / SourceDir resolution."),
        E(2927, "Invalid ShellFolder id", "A shell folder id in the package is wrong.", "Fix the Directory table."),
        E(2932, "Could not create file from script data", "Creating a file from the script failed (usually disk or permissions).", "Check free space and folder permissions."));

    /// <summary>Looks up a process exit code.</summary>
    public static ErrorExplanation? ForExitCode(int code) => ExitCodes.GetValueOrDefault(code);

    /// <summary>Looks up a message number found as "Error N" or "Note: 1: N" in a log.</summary>
    public static ErrorExplanation? ForMessage(int code) => Messages.GetValueOrDefault(code);

    /// <summary>Message numbers that appear in healthy logs and should not be reported as the cause.</summary>
    public static bool IsNoise(int code) => code is 2205 or 2228 or 2262;

    /// <summary>
    /// Notes that appear in healthy logs and in blocked installs alike: 2203 on <c>inprogressinstallinfo.ipi</c> (the
    /// installer probing for an earlier interrupted install) and 1402 on the <c>MS Setup (ACME)\User Info</c> key (the
    /// optional user name and company lookup). They must never be reported as the cause of a failure.
    /// </summary>
    public static bool IsBenign(int code, string message) =>
        (code == 2203 && message.Contains(".ipi", StringComparison.OrdinalIgnoreCase))
        || (code == 1402 && message.Contains("MS Setup (ACME)", StringComparison.OrdinalIgnoreCase));

    private static ErrorExplanation E(int code, string title, string explanation, string fix) =>
        new(code, title, explanation, fix);

    private static Dictionary<int, ErrorExplanation> Build(params ErrorExplanation[] items) =>
        items.ToDictionary(i => i.Code);
}
