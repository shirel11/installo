using Installo.Core.Ids;

namespace Installo.Core.Tests.Ids;

public class DeterministicGuidTests
{
    private static readonly Guid DnsNamespace = Guid.Parse("6ba7b810-9dad-11d1-80b4-00c04fd430c8");

    [Fact]
    public void Matches_rfc_vector_for_dns_namespace()
    {
        var guid = DeterministicGuid.Create(DnsNamespace, "www.example.com");
        Assert.Equal(Guid.Parse("2ed6657d-e927-568b-95e1-2665a8aea6a2"), guid);
    }

    [Fact]
    public void Is_deterministic_and_name_sensitive()
    {
        Assert.Equal(DeterministicGuid.Create(DnsNamespace, "a"), DeterministicGuid.Create(DnsNamespace, "a"));
        Assert.NotEqual(DeterministicGuid.Create(DnsNamespace, "a"), DeterministicGuid.Create(DnsNamespace, "b"));
    }

    [Fact]
    public void Msi_string_is_uppercase_and_braced()
    {
        var text = DeterministicGuid.CreateMsiString(DnsNamespace, "www.example.com");
        Assert.Equal("{2ED6657D-E927-568B-95E1-2665A8AEA6A2}", text);
    }

    [Fact]
    public void Handles_non_ascii_names_as_utf8()
    {
        var guid = DeterministicGuid.Create(DnsNamespace, "שלום");
        Assert.Equal(5, (guid.ToByteArray(bigEndian: true)[6] >> 4));
    }
}
