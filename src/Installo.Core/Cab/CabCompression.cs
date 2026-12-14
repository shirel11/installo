namespace Installo.Core.Cab;

/// <summary>Compression applied to the single folder of a cabinet.</summary>
public enum CabCompression
{
    /// <summary>Files are stored without compression.</summary>
    None,

    /// <summary>MSZIP (deflate based), the most compatible choice.</summary>
    Mszip,

    /// <summary>LZX with a 2^21 byte window (best ratio, slower).</summary>
    Lzx21,
}
