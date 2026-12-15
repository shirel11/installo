namespace Installo.Core.Lifecycle;

/// <summary>Diagnostic codes of the Sandbox lifecycle test (INS7001 to INS7099), shared by the CLI and the server.</summary>
public static class SandboxCodes
{
    /// <summary>A lifecycle step failed.</summary>
    public const string StepFailed = "INS7001";

    /// <summary>The test script inside the Sandbox failed.</summary>
    public const string ScriptFailed = "INS7002";

    /// <summary>Something was left behind after uninstall.</summary>
    public const string LeftBehind = "INS7003";

    /// <summary>An <c>expect</c> assertion did not hold.</summary>
    public const string AssertionFailed = "INS7010";

    /// <summary>An <c>expect</c> assertion could not be evaluated (unknown property, script error).</summary>
    public const string AssertionError = "INS7011";

    /// <summary>An <c>expect</c> assertion was skipped (its step failed or there was no baseline).</summary>
    public const string AssertionSkipped = "INS7012";

    /// <summary>Modify test: a file of a removed optional feature was still present.</summary>
    public const string ModifyStillPresent = "INS7020";

    /// <summary>Modify test: a removed file was not brought back by ADDLOCAL.</summary>
    public const string ModifyNotRestored = "INS7021";

    /// <summary>Rollback test: the forced failure did not run.</summary>
    public const string RollbackNotTested = "INS7022";

    /// <summary>Rollback test: something was left behind by the rolled back install.</summary>
    public const string RollbackLeftBehind = "INS7023";
}
