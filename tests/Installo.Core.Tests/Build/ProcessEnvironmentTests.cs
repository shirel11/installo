using Installo.Core.Build.EmbeddedUi;
using Installo.Core.Msi;

namespace Installo.Core.Tests.Build;

/// <summary>
/// xUnit collection that runs alone, never in parallel with any other test. Every test that changes a process-wide
/// environment variable the build reads (SOURCE_DATE_EPOCH, the native DLL folder) must be in it; otherwise a build
/// running in another test at the same time sees the changed value and the "build twice and compare" tests flake.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessEnvironmentCollection
{
    /// <summary>Collection name used by <see cref="CollectionAttribute"/>.</summary>
    public const string Name = "Process environment";
}

/// <summary>Tests that temporarily change environment variables read by the build.</summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class ProcessEnvironmentTests : BuildTestBase
{
    [Fact]
    public void Build_UsesSourceDateEpochWhenSet()
    {
        var old = Environment.GetEnvironmentVariable("SOURCE_DATE_EPOCH");
        try
        {
            Environment.SetEnvironmentVariable("SOURCE_DATE_EPOCH", "1700000000");
            using var db = MsiDatabase.OpenReadOnly(BuildOk(NewProject()).OutputPath!);
            Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000000).UtcDateTime, db.SummaryInfo.CreateTime);
        }
        finally
        {
            Environment.SetEnvironmentVariable("SOURCE_DATE_EPOCH", old);
        }
    }

    [Fact]
    public void EmbeddedUiLocator_UsesTheEnvironmentOverrideFirst()
    {
        var folder = Path.Combine(Root, "eui", "x64");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, EmbeddedUiRows.DllFileName), "x");
        var old = Environment.GetEnvironmentVariable(EmbeddedUiLocator.DllDirectoryVariable);
        try
        {
            Environment.SetEnvironmentVariable(EmbeddedUiLocator.DllDirectoryVariable, Path.Combine(Root, "eui"));
            Assert.Equal(Path.Combine(folder, EmbeddedUiRows.DllFileName), EmbeddedUiLocator.FindDll("X64")!.FullName);
            Assert.Throws<ArgumentException>(() => EmbeddedUiLocator.FindDll("mips"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(EmbeddedUiLocator.DllDirectoryVariable, old);
        }
    }

    /// <summary>Regression guard: no test outside the serial collection may change an environment variable the build reads.</summary>
    [Fact]
    public void Only_serial_collection_tests_change_build_environment_variables()
    {
        var testsRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        var coreTests = Path.Combine(testsRoot, "Installo.Core.Tests");
        if (!Directory.Exists(coreTests))
        {
            return;   // sources are not next to the binaries (for example a packaged test run)
        }

        var offenders = Directory.EnumerateFiles(coreTests, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => Path.GetFileName(f) != "ProcessEnvironmentTests.cs")
            .Where(f => File.ReadAllText(f) is var text
                && text.Contains("SetEnvironmentVariable", StringComparison.Ordinal)
                && (text.Contains("SOURCE_DATE_EPOCH", StringComparison.Ordinal) || text.Contains("DllDirectoryVariable", StringComparison.Ordinal)))
            .Select(Path.GetFileName)
            .ToList();
        Assert.Empty(offenders);
    }
}
