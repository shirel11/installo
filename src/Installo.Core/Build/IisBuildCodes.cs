namespace Installo.Core.Build;

/// <summary>Diagnostic codes of the IIS feature at build time (INS3130 to INS3139) and its lint hints (INS4130 to INS4139).</summary>
public static class IisBuildCodes
{
    /// <summary>The IIS section is not valid for this package (for example the package is not per-machine).</summary>
    public const string InvalidIis = "INS3130";

    /// <summary>A physical path is not a folder of the package.</summary>
    public const string IisFolderNotPackaged = "INS3131";

    /// <summary>Info: a launch condition was added that stops the install when IIS is not turned on.</summary>
    public const string IisLaunchCondition = "INS3132";

    /// <summary>Warning: a 32-bit package cannot configure IIS on 64-bit Windows.</summary>
    public const string IisPlatformX86 = "INS3133";

    /// <summary>Info: the site is an ASP.NET Core app, which needs the ASP.NET Core Hosting Bundle (IIS module) on the target machine.</summary>
    public const string IisNeedsHostingBundle = "INS4130";

    /// <summary>Info: the IIS Windows features must be turned on before the install (DISM feature names in the message).</summary>
    public const string IisFeaturesHint = "INS4131";

    /// <summary>Warning: an ASP.NET Core site uses a pool with a managed runtime; the recommended setting is no managed code.</summary>
    public const string IisPoolRuntimeForAspNetCore = "INS4132";

    /// <summary>Info: URL Rewrite rules need the IIS URL Rewrite module on the target computer.</summary>
    public const string IisRewriteModule = "INS4133";
}
