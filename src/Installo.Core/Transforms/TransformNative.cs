using System.Runtime.InteropServices;
using Installo.Core.Msi;

namespace Installo.Core.Transforms;

/// <summary>msi.dll entry points for transforms (.mst).</summary>
internal static partial class TransformNative
{
    /// <summary>ERROR_NO_DATA: the two databases have no differences.</summary>
    internal const uint ErrorNoData = 232;

    private const string Dll = "msi.dll";

    [LibraryImport(Dll, EntryPoint = "MsiDatabaseGenerateTransformW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint MsiDatabaseGenerateTransform(MsiHandle database, MsiHandle reference, string? transformFile, int reserved1, int reserved2);

    [LibraryImport(Dll, EntryPoint = "MsiCreateTransformSummaryInfoW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint MsiCreateTransformSummaryInfo(MsiHandle database, MsiHandle reference, string transformFile, int errorConditions, int validation);

    [LibraryImport(Dll, EntryPoint = "MsiDatabaseApplyTransformW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint MsiDatabaseApplyTransform(MsiHandle database, string transformFile, int errorConditions);
}
