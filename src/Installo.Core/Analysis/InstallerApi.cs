using System.Runtime.InteropServices;

namespace Installo.Core.Analysis;

/// <summary>Read-only msi.dll queries used by <see cref="InstalledProductInspector"/>.</summary>
internal static unsafe partial class InstallerApi
{
    private const string Dll = "msi.dll";
    private const uint ErrorMoreData = 234;

    /// <summary>MSIINSTALLCONTEXT_ALL (user managed, user unmanaged, machine).</summary>
    internal const uint ContextAll = 7;

    [LibraryImport(Dll, EntryPoint = "MsiEnumProductsExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint MsiEnumProductsEx(string? product, string? sid, uint context, uint index, char* productCode, out uint installedContext, char* installedSid, ref uint sidLength);

    [LibraryImport(Dll, EntryPoint = "MsiGetProductInfoExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint MsiGetProductInfoEx(string product, string? sid, uint context, string property, char* value, ref uint length);

    [LibraryImport(Dll, EntryPoint = "MsiQueryProductStateW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int MsiQueryProductState(string product);

    [LibraryImport(Dll, EntryPoint = "MsiEnumRelatedProductsW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint MsiEnumRelatedProducts(string upgradeCode, uint reserved, uint index, char* productCode);

    [LibraryImport(Dll, EntryPoint = "MsiGetComponentPathW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MsiGetComponentPath(string product, string component, char* path, ref uint length);

    [LibraryImport(Dll, EntryPoint = "MsiSourceListEnumSourcesW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint MsiSourceListEnumSources(string product, string? sid, uint context, uint options, uint index, char* source, ref uint length);

    /// <summary>One installed product returned by enumeration.</summary>
    internal sealed record Enumerated(string ProductCode, uint Context, string? Sid);

    /// <summary>Lists installed products visible to the current user (per-machine and own per-user).</summary>
    internal static List<Enumerated> EnumerateProducts()
    {
        var list = new List<Enumerated>();
        var code = stackalloc char[39];
        var sid = stackalloc char[256];
        for (uint i = 0; ; i++)
        {
            uint sidLen = 256;
            var rc = MsiEnumProductsEx(null, null, ContextAll, i, code, out var ctx, sid, ref sidLen);
            if (rc != 0)
                break;
            list.Add(new Enumerated(new string(code), ctx, sidLen > 0 ? new string(sid, 0, (int)sidLen) : null));
        }

        return list;
    }

    /// <summary>Reads one product property, or null when it is not available.</summary>
    internal static string? GetProductInfo(Enumerated p, string property)
    {
        var sid = p.Context == 4 ? null : p.Sid;
        uint len = 512;
        var buffer = new char[len];
        for (var attempt = 0; attempt < 2; attempt++)
        {
            fixed (char* b = buffer)
            {
                var rc = MsiGetProductInfoEx(p.ProductCode, sid, p.Context, property, b, ref len);
                if (rc == 0)
                    return new string(b, 0, (int)len);
                if (rc != ErrorMoreData)
                    return null;
            }

            len++;
            buffer = new char[len];
        }

        return null;
    }

    /// <summary>Products that share an UpgradeCode and are installed.</summary>
    internal static List<string> RelatedProducts(string upgradeCode)
    {
        var list = new List<string>();
        var code = stackalloc char[39];
        for (uint i = 0; MsiEnumRelatedProducts(upgradeCode, 0, i, code) == 0; i++)
            list.Add(new string(code));
        return list;
    }

    /// <summary>Gets the install state of a component (INSTALLSTATE value) for a product.</summary>
    internal static int ComponentState(string productCode, string componentId)
    {
        uint len = 0;
        return MsiGetComponentPath(productCode, componentId, null, ref len);
    }

    /// <summary>Network and URL sources of the product.</summary>
    internal static List<string> Sources(Enumerated p)
    {
        var list = new List<string>();
        var sid = p.Context == 4 ? null : p.Sid;
        var buffer = stackalloc char[1024];
        foreach (var type in new uint[] { 1, 2 })
        {
            for (uint i = 0; ; i++)
            {
                uint len = 1024;
                if (MsiSourceListEnumSources(p.ProductCode, sid, p.Context, type, i, buffer, ref len) != 0)
                    break;
                list.Add(new string(buffer, 0, (int)len));
            }
        }

        return list;
    }
}
