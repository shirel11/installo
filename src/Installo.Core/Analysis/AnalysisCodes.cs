namespace Installo.Core.Analysis;

/// <summary>Diagnostic codes of log analysis, the installed product check and the MSI explanation (INS8001 to INS8299).</summary>
public static class AnalysisCodes
{
    /// <summary><c>installo log</c>: the logged operation failed.</summary>
    public const string LogOperationFailed = "INS8001";

    /// <summary><c>installo log</c>: the log has no final result.</summary>
    public const string LogNoResult = "INS8002";

    /// <summary><c>installo log</c>: the operation succeeded but a restart is required.</summary>
    public const string LogRestartRequired = "INS8003";

    /// <summary><c>installo log</c>: files were in use.</summary>
    public const string LogFilesInUse = "INS8004";

    /// <summary><c>installo doctor</c>: no installed product matches the query.</summary>
    public const string ProductNotFound = "INS8101";

    /// <summary><c>installo doctor</c>: the install state is not DEFAULT.</summary>
    public const string InstallStateNotDefault = "INS8102";

    /// <summary><c>installo doctor</c>: the cached MSI is missing or not registered.</summary>
    public const string CachedMsiMissing = "INS8103";

    /// <summary><c>installo doctor</c>: components have a missing or broken key path.</summary>
    public const string BrokenKeyPaths = "INS8104";

    /// <summary><c>installo doctor</c>: a restart is pending.</summary>
    public const string RestartPending = "INS8105";

    /// <summary><c>installo doctor</c>: no Add/Remove Programs entry was found.</summary>
    public const string NoArpEntry = "INS8106";

    /// <summary><c>installo doctor</c>: other installed products share the UpgradeCode.</summary>
    public const string SharedUpgradeCode = "INS8107";

    /// <summary><c>installo doctor</c>: more than one product matched the query.</summary>
    public const string MultipleMatches = "INS8108";

    /// <summary><c>installo doctor</c>: the cached package could not be read.</summary>
    public const string CachedPackageUnreadable = "INS8109";

    /// <summary><c>installo explain</c>: custom actions run code as SYSTEM.</summary>
    public const string ExplainCustomActionsAsSystem = "INS8201";

    /// <summary><c>installo explain</c>: the MSI is not digitally signed.</summary>
    public const string ExplainNotSigned = "INS8202";

    /// <summary><c>installo explain</c>: the package can request a restart.</summary>
    public const string ExplainCanRestart = "INS8203";
}
