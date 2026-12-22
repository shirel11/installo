namespace Installo.Core.Pipeline;

/// <summary>Diagnostic codes of the shared build pipeline (3xxx, build area).</summary>
public static class PipelineCodes
{
    /// <summary>A version given by the caller (not the YAML) is not a valid product version.</summary>
    public const string InvalidVersionOverride = "INS3100";

    /// <summary>MSBuild task: building MSI packages needs Windows. The task assembly cannot reference Core, so it repeats this literal.</summary>
    public const string MsBuildNotWindows = "INS3101";

    /// <summary>MSBuild task: the packaged build host was not found or could not start. The task assembly repeats this literal.</summary>
    public const string MsBuildHostMissing = "INS3102";

    /// <summary>Warning: ICE validation was skipped because the cube file (darice.cub or mergemod.cub) was not found.</summary>
    public const string IceSkipped = "INS3187";
}
