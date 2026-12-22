using System.Reflection;
using Installo.Core.Lifecycle;

namespace Installo.Core.Tests.Lifecycle;

public sealed class SandboxCodesTests
{
    [Fact]
    public void CodesAreUniqueAndInTheLifecycleRange()
    {
        var codes = typeof(SandboxCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (string)f.GetRawConstantValue()!).ToList();

        Assert.NotEmpty(codes);
        Assert.Equal(codes.Count, codes.Distinct().Count());
        Assert.All(codes, c => Assert.InRange(int.Parse(c.AsSpan(3), System.Globalization.CultureInfo.InvariantCulture), 7001, 7099));
    }
}
