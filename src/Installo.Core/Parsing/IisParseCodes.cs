namespace Installo.Core.Parsing;

/// <summary>Diagnostic codes of the <c>iis:</c> section (INS1090 to INS1095, INS1295 and INS1296).</summary>
public static class IisParseCodes
{
    /// <summary>An application pool is not valid (name, runtime, pipeline, identity, start mode or a time value).</summary>
    public const string InvalidAppPool = "INS1090";

    /// <summary>An account identity has no password property, the password is not a <c>[PROPERTY]</c> reference, or a built-in identity has a password.</summary>
    public const string InvalidPoolPassword = "INS1091";

    /// <summary>A site, application or virtual directory is not valid (name, URL path, physical path or type).</summary>
    public const string InvalidSite = "INS1092";

    /// <summary>A binding is not valid (protocol, address, port, host name or certificate).</summary>
    public const string InvalidBinding = "INS1093";

    /// <summary>A pool, site or application is defined twice.</summary>
    public const string DuplicateIisItem = "INS1094";

    /// <summary>Warning: a pool runs as LocalSystem.</summary>
    public const string PoolRunsAsLocalSystem = "INS1095";

    /// <summary>A setting of a site or application is not valid (authentication, default documents, compression, request limits, handlers or modules).</summary>
    public const string InvalidIisSetting = "INS1295";

    /// <summary>A URL Rewrite rule is not valid (a missing or extra 'to', or a redirect type on a rule that does not redirect).</summary>
    public const string InvalidRewriteRule = "INS1296";
}
