namespace Installo.Core.Build;

/// <summary>Diagnostic codes of the shell integration build step (INS311x).</summary>
public static class ShellBuildCodes
{
    /// <summary>The program of a file association, protocol or context menu entry is not among the installed files.</summary>
    public const string ProgramNotInstalled = "INS3110";
    /// <summary>The icon file of a shell entry is not among the installed files.</summary>
    public const string IconNotInstalled = "INS3111";
    /// <summary>A shell entry produces a value that does not fit the registry (empty or too long key, invalid derived ProgId).</summary>
    public const string InvalidShellValue = "INS3112";
    /// <summary>Two shell entries write the same registry value (same ProgId, extension, scheme or menu id).</summary>
    public const string DuplicateShellRegistry = "INS3113";
}
