using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Signing;

namespace Installo.Cli;

/// <summary>Maps the YAML <c>signing:</c> section to <see cref="SigningOptions"/>. The logic lives in Core so MSBuild shares it.</summary>
internal static class SigningMapper
{
    /// <summary>See <see cref="Installo.Core.Pipeline.SigningMapper.Map"/>.</summary>
    public static (SigningOptions? Options, Diagnostic? Error) Map(SigningSpec? spec, string yamlDirectory) =>
        Installo.Core.Pipeline.SigningMapper.Map(spec, yamlDirectory);
}
