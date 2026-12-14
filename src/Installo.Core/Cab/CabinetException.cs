namespace Installo.Core.Cab;

/// <summary>Raised when cabinet creation through cabinet.dll (FCI) fails.</summary>
public sealed class CabinetException : Exception
{
    /// <summary>Creates the exception with the FCI error codes (ERF.erfOper and ERF.erfType).</summary>
    public CabinetException(string message, int errorOperation = 0, int errorType = 0, Exception? inner = null)
        : base(message, inner)
    {
        ErrorOperation = errorOperation;
        ErrorType = errorType;
    }

    /// <summary>The FCI error code (FCIERROR_*), or 0 when not an FCI error.</summary>
    public int ErrorOperation { get; }

    /// <summary>The system or C runtime error value reported by FCI (ERF.erfType).</summary>
    public int ErrorType { get; }
}
