namespace Installo.Core.Signing;

/// <summary>Diagnostic codes of code signing (INS5001 to INS5199).</summary>
public static class SigningCodes
{
    /// <summary><c>signtool.exe</c> was not found.</summary>
    public const string SignToolNotFound = "INS5001";

    /// <summary>The signing options are invalid or incomplete.</summary>
    public const string InvalidOptions = "INS5002";

    /// <summary>Signing failed.</summary>
    public const string SigningFailed = "INS5003";

    /// <summary>The timestamp server failed after all retries.</summary>
    public const string TimestampFailed = "INS5004";

    /// <summary>A file to sign was not found.</summary>
    public const string FileNotFound = "INS5005";

    /// <summary>A binary that will be packaged has no Authenticode signature.</summary>
    public const string UnsignedBinary = "INS5101";
}
