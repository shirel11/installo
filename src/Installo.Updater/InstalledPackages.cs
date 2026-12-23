using System.Runtime.InteropServices;

namespace Installo.Updater;

/// <summary>Finds the packages Windows Installer keeps of installed products (<c>%windir%\Installer</c>, writable by administrators only).</summary>
internal static partial class InstalledPackages
{
    [LibraryImport("msi.dll", EntryPoint = "MsiEnumRelatedProductsW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint MsiEnumRelatedProducts(string upgradeCode, uint reserved, uint index, [Out] char[] productCode);

    [LibraryImport("msi.dll", EntryPoint = "MsiGetProductInfoW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint MsiGetProductInfo(string product, string property, [Out] char[] value, ref uint length);

    /// <summary>The cached packages of the installed products with an upgrade code. They keep the Authenticode signature of the original package.</summary>
    public static IEnumerable<string> Find(Guid upgradeCode)
    {
        if (upgradeCode == Guid.Empty)
        {
            yield break;
        }

        var code = new char[39];
        for (uint i = 0; MsiEnumRelatedProducts(upgradeCode.ToString("B").ToUpperInvariant(), 0, i, code) == 0; i++)
        {
            var path = new char[1024];
            var length = (uint)path.Length;
            if (MsiGetProductInfo(new string(code, 0, 38), "LocalPackage", path, ref length) == 0 && length > 0)
            {
                yield return new string(path, 0, (int)length);
            }
        }
    }
}
