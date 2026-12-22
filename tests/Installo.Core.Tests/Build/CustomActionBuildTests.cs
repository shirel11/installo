using System.Runtime.InteropServices;
using System.Text;
using Installo.Core.Build;
using Installo.Core.Build.CustomActions;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi;

namespace Installo.Core.Tests.Build;

/// <summary>Rows planned for the <c>customActions</c> section, and .NET actions run through a real MSI session (no install).</summary>
// Alone: the .NET tests open real installer sessions and start dotnet processes, which time out under the full parallel load.
[Collection(ProcessEnvironmentCollection.Name)]
public sealed partial class CustomActionBuildTests : BuildTestBase
{
    private InstalloProject With(params CustomActionSpec[] actions) => NewProject(p => p with { CustomActions = actions });

    private static CustomActionSpec Exe(string id, CustomActionExecution execute = CustomActionExecution.Deferred) =>
        new(id, CustomActionKind.Exe, @"app\Tool.exe", null, execute);

    private static Dictionary<string, int> Sequence(string msi, string table = "InstallExecuteSequence") =>
        Query(msi, $"SELECT `Action`, `Sequence` FROM `{table}`", 2).ToDictionary(r => r[0]!, r => int.Parse(r[1]!));

    private static (int Type, string? Source, string? Target) Action(string msi, string id)
    {
        var row = Assert.Single(Query(msi, $"SELECT `Type`, `Source`, `Target` FROM `CustomAction` WHERE `Action` = '{id}'", 3));
        return (int.Parse(row[0]!), row[1], row[2]);
    }

    [Fact]
    public void SetPropertyIsImmediateAndPlacedAfterItsNeighbour()
    {
        var msi = BuildOk(With(new CustomActionSpec("SetUrl", CustomActionKind.SetProperty, "SERVICE_URL", "https://[HOST]/", CustomActionExecution.Immediate) { After = "AppSearch" })).OutputPath!;

        Assert.Equal((51, "SERVICE_URL", "https://[HOST]/"), Action(msi, "SetUrl"));
        // AppSearch is not used by this package, so its suggested number (400) is the neighbour.
        Assert.Equal(401, Sequence(msi)["SetUrl"]);
    }

    [Fact]
    public void DeferredExeWithDataGetsASetterAndHiddenData()
    {
        var msi = BuildOk(With(Exe("Prep") with { Data = "DIR=[INSTALLDIR]", Target = "--quiet" })).OutputPath!;

        Assert.Equal((2 | 1024 | 2048 | 8192, "Prep", "--quiet"), Action(msi, "Prep"));
        Assert.Single(Query(msi, "SELECT `Name` FROM `Binary` WHERE `Name` = 'Prep'", 1));
        Assert.Equal((51, "Prep", "DIR=[INSTALLDIR]"), Action(msi, "Prep_Data"));

        var seq = Sequence(msi);
        Assert.InRange(seq["Prep_Data"], seq["InstallValidate"] + 1, seq["InstallInitialize"] - 1);
        Assert.InRange(seq["Prep"], seq["PublishProduct"] + 1, seq["InstallFinalize"] - 1);
        Assert.Contains("Prep", Properties(msi)["MsiHiddenProperties"].Split(';'));
    }

    [Fact]
    public void ExecutionKindsAndOptionsSetTheTypeBits()
    {
        var msi = BuildOk(With(
            Exe("Undo", CustomActionExecution.Rollback) with { Impersonate = true },
            Exe("Done", CustomActionExecution.Commit) with { ContinueOnError = true },
            new CustomActionSpec("Ui", CustomActionKind.SetProperty, "X", "1", CustomActionExecution.Immediate) { Sequence = CustomActionSequence.Both })).OutputPath!;

        Assert.Equal(2 | 256 | 1024 | 8192, Action(msi, "Undo").Type);
        Assert.Equal(2 | 64 | 512 | 1024 | 2048 | 8192, Action(msi, "Done").Type);
        Assert.Equal(51 | 256, Action(msi, "Ui").Type);
        Assert.Contains("Ui", Sequence(msi).Keys);
        Assert.Contains("Ui", Sequence(msi, "InstallUISequence").Keys);
    }

    [Fact]
    public void PlacementFollowsOtherCustomActionsInAnyOrderAndKeepsYamlOrder()
    {
        var msi = BuildOk(With(
            Exe("Second") with { After = "First" },
            Exe("First") with { Before = "InstallFiles" },
            Exe("Third") with { Before = "InstallFiles" })).OutputPath!;

        var seq = Sequence(msi);
        Assert.True(seq["First"] < seq["Second"], "Second is after First");
        Assert.True(seq["First"] < seq["Third"] && seq["Third"] < seq["InstallFiles"], "both 'before' actions keep YAML order and stay before InstallFiles");
    }

    [Fact]
    public void BeforeAnotherCustomActionTakesItsPlaceInAnyOrder()
    {
        var msi = BuildOk(With(
            Exe("Migrate", CustomActionExecution.Deferred),
            Exe("MigrateUndo", CustomActionExecution.Rollback) with { Before = "Migrate" },
            Exe("Later", CustomActionExecution.Deferred) with { Before = "Last" },
            Exe("Last", CustomActionExecution.Deferred) with { After = "Migrate" })).OutputPath!;

        var seq = Sequence(msi);
        Assert.True(seq["MigrateUndo"] < seq["Migrate"], "the rollback action is before the action it undoes");
        Assert.True(seq["Migrate"] < seq["Later"] && seq["Later"] < seq["Last"], "a 'before' placed earlier in YAML than its target still lands before it");
        Assert.True(seq["Last"] < seq["InstallFinalize"]);
    }

    [Fact]
    public void WhenAndFeatureBuildTheCondition()
    {
        var msi = BuildOk(With(Exe("A") with { When = [ScriptPhase.Install, ScriptPhase.Uninstall], Condition = "VersionNT >= 603" })).OutputPath!;
        var condition = Assert.Single(Query(msi, "SELECT `Condition` FROM `InstallExecuteSequence` WHERE `Action` = 'A'", 1))[0];
        Assert.Equal("((NOT Installed) OR (REMOVE~=\"ALL\" AND NOT UPGRADINGPRODUCTCODE)) AND (VersionNT >= 603)", condition);
    }

    [Fact]
    public void UninstallOnlyDeferredActionRunsBeforeTheFilesAreRemoved()
    {
        var msi = BuildOk(With(Exe("Cleanup") with { When = [ScriptPhase.Uninstall] })).OutputPath!;
        var seq = Sequence(msi);
        Assert.InRange(seq["Cleanup"], seq["InstallInitialize"] + 1, seq["RemoveFiles"] - 1);
    }

    [Theory]
    [InlineData("InstallFinalize", false, CustomActionCodes.InvalidPlacement)]
    [InlineData("CostFinalize", false, CustomActionCodes.InvalidPlacement)]
    [InlineData("InstalFiles", true, CustomActionCodes.InvalidPlacement)]
    public void BadPlacementIsAnError(string neighbour, bool before, string code)
    {
        var spec = before ? Exe("A") with { Before = neighbour } : Exe("A") with { After = neighbour };
        var result = Build(With(spec));
        Assert.Contains(Errors(result), d => d.Code == code);
    }

    [Fact]
    public void PlacementCycleIsAnError()
    {
        var result = Build(With(Exe("A") with { After = "B" }, Exe("B") with { After = "A" }));
        Assert.Contains(Errors(result), d => d.Code == CustomActionCodes.NoSlot);
    }

    [Fact]
    public void MissingFileIsAnError()
    {
        var result = Build(With(new CustomActionSpec("A", CustomActionKind.Exe, "nope.exe", null, CustomActionExecution.Deferred)));
        Assert.Contains(Errors(result), d => d.Code == CustomActionCodes.FileNotFound);
    }

    [Fact]
    public void NativeDllMustExportTheEntryAndMatchThePlatform()
    {
        var dll = Path.Combine(Project, "kernel.dll");
        File.Copy(Path.Combine(Environment.SystemDirectory, "kernel32.dll"), dll);

        // The system kernel32.dll matches the machine the tests run on, so build for that platform.
        var arm64 = RuntimeInformation.OSArchitecture == Architecture.Arm64;
        var host = arm64 ? Platform.Arm64 : Platform.X64;
        InstalloProject OnHost(string entry) => NewProject(p => p with
        {
            Platform = host,
            CustomActions = [new CustomActionSpec("Wait", CustomActionKind.Dll, "kernel.dll", entry, CustomActionExecution.Immediate)],
        });

        var good = BuildOk(OnHost("Sleep")).OutputPath!;
        Assert.Equal((1, "Wait", "Sleep"), Action(good, "Wait"));

        var missing = Build(OnHost("Sleeep"));
        Assert.Contains(Errors(missing), d => d.Code == CustomActionCodes.BadDll && d.Message.Contains("Did you mean 'Sleep'", StringComparison.Ordinal));

        var x86 = Build(NewProject(p => p with
        {
            Platform = Platform.X86,
            CustomActions = [new CustomActionSpec("Wait", CustomActionKind.Dll, "kernel.dll", "Sleep", CustomActionExecution.Immediate)],
        }));
        Assert.Contains(Errors(x86), d => d.Code == CustomActionCodes.BadDll && d.Message.Contains(arm64 ? "arm64" : "x64", StringComparison.Ordinal));
    }

    [Fact]
    public void SetDirectoryNeedsAKnownDirectory()
    {
        var result = Build(With(new CustomActionSpec("D", CustomActionKind.SetDirectory, "NOPE", "C:\\x", CustomActionExecution.Immediate)));
        Assert.Contains(Errors(result), d => d.Code == CustomActionCodes.InvalidPlacement);

        var ok = BuildOk(With(new CustomActionSpec("D", CustomActionKind.SetDirectory, "INSTALLDIR", "[ProgramFiles64Folder]Other\\", CustomActionExecution.Immediate))).OutputPath!;
        Assert.Equal(35, Action(ok, "D").Type);
    }

    // ---- .NET actions -------------------------------------------------------------------------------------------------------------------

    /// <summary>The built sample actions (tests/Installo.ManagedActions.TestActions), or null.</summary>
    internal static string? TestActionsAssembly()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var project = Path.Combine(dir.FullName, "tests", "Installo.ManagedActions.TestActions", "bin");
            if (Directory.Exists(project))
            {
                return Directory.EnumerateFiles(project, "Installo.ManagedActions.TestActions.dll", SearchOption.AllDirectories)
                    .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            }
        }

        return null;
    }

    private CustomActionSpec DotNet(string id, string method, CustomActionExecution execute)
    {
        var assembly = TestActionsAssembly() ?? throw new InvalidOperationException("The test actions are not built.");
        return new CustomActionSpec(id, CustomActionKind.DotNet, assembly, "Installo.ManagedActions.TestActions.TestActions." + method, execute);
    }

    [NativeCaFact]
    public void DotNetActionsUseTheNativeDllAndThePackedAssembly()
    {
        var msi = BuildOk(With(
            DotNet("Echo", "Echo", CustomActionExecution.Immediate),
            DotNet("Later", "ReadData", CustomActionExecution.Deferred) with { Data = "A=[ProductName]" })).OutputPath!;

        Assert.Equal((1, NativeCustomActions.BinaryName, "Installo_Managed01"), Action(msi, "Echo"));
        Assert.Equal((1 | 1024 | 2048 | 8192, NativeCustomActions.BinaryName, "Installo_ManagedDeferred"), Action(msi, "Later"));
        Assert.Equal((1, NativeCustomActions.BinaryName, "Installo_ManagedSchedule"), Action(msi, PackagePlannerNames.ManagedSchedule));
        Assert.Equal(new string?[] { "Installo_Managed01", "Echo", "Installo.ManagedActions.TestActions.TestActions.Echo", null, "No" },
            Assert.Single(Query(msi, "SELECT `Export`, `Binary`, `Entry`, `Data`, `Deferred` FROM `InstalloManagedAction` WHERE `Action` = 'Echo'", 5)));
        Assert.Equal(new string?[] { null, "Later", "Installo.ManagedActions.TestActions.TestActions.ReadData", "A=[ProductName]", "Yes" },
            Assert.Single(Query(msi, "SELECT `Export`, `Binary`, `Entry`, `Data`, `Deferred` FROM `InstalloManagedAction` WHERE `Action` = 'Later'", 5)));

        var seq = Sequence(msi);
        Assert.InRange(seq[PackagePlannerNames.ManagedSchedule], seq["InstallValidate"] + 1, seq["InstallInitialize"] - 1);
        Assert.Contains("Later", Properties(msi)["MsiHiddenProperties"].Split(';'));
    }

    [TestActionsFact]
    public void PayloadHoldsTheAssemblyTheHostAndAGeneratedRuntimeConfig()
    {
        var assembly = TestActionsAssembly();
        var runtime = ManagedActionPayload.ReadRuntime(assembly!, null);
        Assert.Equal(8, runtime.Major);
        Assert.Equal("dotnet-runtime-8", runtime.PrerequisiteId);

        var path = Path.Combine(Root, "payload.bin");
        ManagedActionPayload.Pack(assembly!, runtime with { Major = 9 }, path);
        var (name, files) = ManagedActionPayload.Read(path);
        Assert.Equal("Installo.ManagedActions.TestActions.dll", name);
        var names = files.Select(f => f.Name).ToList();
        Assert.Contains("Installo.ManagedActions.TestActions.dll", names);
        Assert.Contains(ManagedActionPayload.HostFileName, names);
        Assert.Equal(names.Order(StringComparer.Ordinal), names);
        Assert.Single(names, n => n.StartsWith("Installo.ManagedActions.runtimeconfig", StringComparison.Ordinal));
        var config = Encoding.UTF8.GetString(files.Single(f => f.Name == "Installo.ManagedActions.runtimeconfig.json").Content);
        Assert.Contains("\"rollForward\": \"LatestMajor\"", config);
        Assert.Contains("\"version\": \"9.0.0\"", config);
    }

    [Fact]
    public void NativeAndFrameworkAssembliesAreRejected()
    {
        var native = Path.Combine(Project, "kernel.dll");
        File.Copy(Path.Combine(Environment.SystemDirectory, "kernel32.dll"), native);
        var ex = Assert.Throws<ManagedPayloadException>(() => ManagedActionPayload.ReadRuntime(native, null));
        Assert.Equal(CustomActionCodes.BadAssembly, ex.Code);

        var result = Build(With(new CustomActionSpec("Wait", CustomActionKind.Dll, typeof(Assert).Assembly.Location, "X", CustomActionExecution.Immediate)));
        Assert.Contains(Errors(result), d => d.Code == CustomActionCodes.BadDll && d.Message.Contains("dotnet:", StringComparison.Ordinal));
    }

    /// <summary>Runs an immediate .NET action in a real session (MsiOpenPackage + MsiDoAction): nothing is installed.</summary>
    [DotNetCaFact]
    public void ImmediateDotNetActionReadsAndSetsPropertiesThroughThePipe()
    {
        var msi = BuildOk(With(
            DotNet("Echo", "Echo", CustomActionExecution.Immediate),
            DotNet("Boom", "Throws", CustomActionExecution.Immediate),
            DotNet("Stop", "Cancel", CustomActionExecution.Immediate))).OutputPath!;

        using var session = MsiSession.Open(msi);
        session.SetProperty("INPUT", "hi");
        session.Expect(0, "Echo");
        Assert.Equal("hi|Test App|True", session.GetProperty("RESULT"));

        session.Expect(1603, "Boom");
        session.Expect(1602, "Stop");
    }

    /// <summary>
    /// Deferred path without an install: the scheduler sets the CustomActionData property; a test-only immediate action calls the deferred runner
    /// with that data. This covers the schedule, base64 transport and the deferred entry point.
    /// </summary>
    [DotNetCaFact]
    public void DeferredDotNetActionGetsItsDataThroughTheScheduler()
    {
        var msi = BuildOk(With(DotNet("Later", "ReadData", CustomActionExecution.Deferred) with { Data = "A=[ProductName];B=two" })).OutputPath!;
        using (var db = MsiDatabase.OpenTransact(msi))
        {
            db.Execute("INSERT INTO `CustomAction` (`Action`, `Type`, `Source`, `Target`) VALUES (?, ?, ?, ?)", "RunLater", 1, NativeCustomActions.BinaryName, "Installo_ManagedDeferred");
            db.Commit();
        }

        using var session = MsiSession.Open(msi);
        session.Expect(0, PackagePlannerNames.ManagedSchedule);
        var data = session.GetProperty("Later");
        Assert.Contains("Entry=Installo.ManagedActions.TestActions.TestActions.ReadData", data);
        Assert.Contains("Data.00001V=Test App\u001FData.00002T=;B=two", data);

        session.SetProperty("CustomActionData", data);
        session.Expect(0, "RunLater");
        Assert.Equal("Test App|two|True", session.GetProperty("RESULT"));
    }

    /// <summary>A property value with the separators of the data format stays one value, end to end through the native DLL and the .NET host.</summary>
    [DotNetCaFact]
    public void AValueCannotAddAKeyToTheDataOfADotNetAction()
    {
        var msi = BuildOk(With(DotNet("Later", "ReadData", CustomActionExecution.Deferred) with { Data = "A=[INPUT];B=50% two" })).OutputPath!;
        using (var db = MsiDatabase.OpenTransact(msi))
        {
            db.Execute("INSERT INTO `CustomAction` (`Action`, `Type`, `Source`, `Target`) VALUES (?, ?, ?, ?)", "RunLater", 1, NativeCustomActions.BinaryName, "Installo_ManagedDeferred");
            db.Commit();
        }

        using var session = MsiSession.Open(msi);
        session.SetProperty("INPUT", "x;B=evil;%3B=1");
        session.Expect(0, PackagePlannerNames.ManagedSchedule);
        session.SetProperty("CustomActionData", session.GetProperty("Later"));
        session.Expect(0, "RunLater");
        Assert.Equal("x;B=evil;%3B=1|50% two|True", session.GetProperty("RESULT"));

        // A control character could forge a field of the record: refused before anything is scheduled.
        session.SetProperty("INPUT", "x\u001FEntry=Evil");
        session.Expect(1603, PackagePlannerNames.ManagedSchedule);
    }

    [Fact]
    public void SessionDecodesTheDataOfTheNativeSide()
    {
        // The text EncodePairs (pinned.cpp) makes of "A=[X];B=50%" with X = "x;B=evil%3B"; the native self test checks the encoder.
        var session = new Installo.ManagedActions.Session(Stream.Null, "A=x%3BB%3Devil%253B;B=50%25", 1);
        Assert.Equal("x;B=evil%3B", session.GetData("A"));
        Assert.Equal("50%", session.GetData("b"));
        Assert.Null(session.GetData("C"));
        Assert.Equal("A=x;B=evil%3B;B=50%", session.CustomActionData);
    }

    [NativeCaFact]
    public void DeferredDotNetActionSavesItsValuesAtFirstInstall()
    {
        var msi = BuildOk(With(DotNet("Later", "ReadData", CustomActionExecution.Deferred) with { Data = "A=[INPUT]" })).OutputPath!;
        var sequence = Sequence(msi);
        Assert.True(sequence[PackagePlannerNames.ManagedSchedule] < sequence["InstalloSettingsRollback"] && sequence["InstalloSettingsRollback"] < sequence["InstalloSettingsExec"]);
        Assert.Contains("InstalloCommit", sequence.Keys);

        using var session = MsiSession.Open(msi);
        session.SetProperty("INPUT", "first");
        session.Expect(0, PackagePlannerNames.ManagedSchedule);
        Assert.Contains("P.INPUT=first", session.GetProperty("InstalloSettingsExec").Split('\u001F'));
    }

    [Fact]
    public void EnvironmentReferenceInDotNetDataIsAnError() =>
        Assert.Contains(Errors(Build(With(new CustomActionSpec("Later", CustomActionKind.DotNet, typeof(CustomActionBuildTests).Assembly.Location, "A.B.C", CustomActionExecution.Deferred) { Data = "A=[%TEMP]" }))),
            d => d.Code == BuildCodes.NativeReferenceNotExpanded);

    [TestActionsFact]
    public void BracesAndFrozenRunPropertiesInDotNetDataWarn()
    {
        var result = Build(With(DotNet("Later", "ReadData", CustomActionExecution.Deferred) with { Data = "A={[INPUT]};B=[PATCH]" }));
        Assert.Contains(result.Diagnostics, d => d.Code == ScriptCodes.BracesAreLiteral && d.Severity == Severity.Warning);
        Assert.Contains(result.Diagnostics, d => d.Code == ScriptCodes.RunPropertyIsFrozen && d.Severity == Severity.Warning);
    }

    [Fact]
    public void NativeActionsThatGetAUserValueAsSystemInARepairWarn()
    {
        bool Warns(CustomActionSpec spec, params CustomActionSpec[] more) =>
            BuildOk(With([spec, .. more])).Diagnostics.Any(d => d.Code == CustomActionCodes.UserValueInMaintenance && d.Severity == Severity.Warning);

        Assert.True(Warns(Exe("A") with { Data = "S=[SERVER]" }), "no 'when': runs in a repair too");
        Assert.True(Warns(Exe("A") with { Target = "/s [SERVER]", When = [ScriptPhase.Uninstall] }), "exe arguments count as well");
        Assert.True(Warns(Exe("A") with { Data = "[Url]" }, new CustomActionSpec("SetUrl", CustomActionKind.SetProperty, "Url", "https://[HOST]/", CustomActionExecution.Immediate)), "a private property filled from a public one");
        Assert.False(Warns(Exe("A") with { Data = "V=[ProductVersion]" }), "a private property cannot be given on the command line");
        Assert.False(Warns(Exe("A") with { Data = "S=[SERVER]", When = [ScriptPhase.Install] }), "first install only");
        Assert.False(Warns(Exe("A") with { Data = "S=[SERVER]", Condition = "NOT Installed" }), "first install only, by condition");
        Assert.True(Warns(Exe("A") with { Data = "S=[SERVER]", Condition = "NOT Installed OR REINSTALL" }), "the condition includes a repair");
        Assert.False(Warns(Exe("A") with { Data = "S=[SERVER]", Impersonate = true }), "runs as the user");
    }

    /// <summary>Names of the planner constants used by the tests.</summary>
    private static class PackagePlannerNames
    {
        public const string ManagedSchedule = "InstalloManagedSchedule";
    }
}

/// <summary>Runs only when the .NET test actions are built.</summary>
public sealed class TestActionsFactAttribute : FactAttribute
{
    public TestActionsFactAttribute()
    {
        if (CustomActionBuildTests.TestActionsAssembly() is null)
        {
            Skip = "The .NET test actions are not built.";
        }
    }
}

/// <summary>Runs only when the native DLL, the .NET test actions and a dotnet runtime are available.</summary>
public sealed class DotNetCaFactAttribute : FactAttribute
{
    public DotNetCaFactAttribute()
    {
        if (NativeCustomActions.FindDll("x64") is null)
        {
            Skip = "The native custom action DLL (x64) is not built. Run src\\Native\\CustomActions\\build-native.ps1.";
        }
        else if (CustomActionBuildTests.TestActionsAssembly() is null)
        {
            Skip = "The .NET test actions are not built.";
        }
        else if (!File.Exists(Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? @"C:\Program Files", "dotnet", "dotnet.exe")))
        {
            Skip = "dotnet.exe is not installed in Program Files.";
        }
    }
}

/// <summary>A Windows Installer session opened on a package without installing it.</summary>
internal sealed partial class MsiSession : IDisposable
{
    private readonly uint _handle;

    private MsiSession(uint handle) => _handle = handle;

    private string? _log;

    public static MsiSession Open(string msi)
    {
        MsiSetInternalUI(2 /* INSTALLUILEVEL_NONE */, IntPtr.Zero);
        // MsiEnableLog is process wide and would break other installer tests running in parallel, so only on request.
        var log = Environment.GetEnvironmentVariable("INSTALLO_TEST_MSI_LOG") == "1" ? Path.ChangeExtension(msi, ".log") : null;
        if (log is not null)
        {
            MsiEnableLog(0x7FFF /* every message kind */, log, 2 /* flush each line */);
        }

        // Flag 0: with MSIOPENPACKAGEFLAGS_IGNOREMACHINESTATE the engine is "restricted" and refuses custom actions (as in IceValidator).
        // 1618: another install holds the installer mutex; wait for it.
        var rc = MsiOpenPackageEx(msi, 0, out var handle);
        for (var attempt = 0; rc == 1618 && attempt < 60; attempt++)
        {
            Thread.Sleep(2000);
            rc = MsiOpenPackageEx(msi, 0, out handle);
        }

        Assert.True(rc == 0, $"MsiOpenPackageEx failed with {rc}.");
        return new MsiSession(handle) { _log = log };
    }

    public uint DoAction(string action) => MsiDoAction(_handle, action);

    /// <summary>Runs an action and fails with the end of the session log when it does not return the expected code.</summary>
    public void Expect(uint expected, string action)
    {
        var rc = DoAction(action);
        if (rc != expected)
        {
            var log = "";
            if (_log is not null && File.Exists(_log))
            {
                using var reader = new StreamReader(new FileStream(_log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                log = reader.ReadToEnd();
            }

            Assert.Fail($"{action} returned {rc}, expected {expected}. Set INSTALLO_TEST_MSI_LOG=1 for the installer log.\n{(log.Length > 6000 ? log[^6000..] : log)}");
        }
    }

    public void SetProperty(string name, string value) => Assert.Equal(0u, MsiSetProperty(_handle, name, value));

    public string GetProperty(string name)
    {
        uint size = 0;
        var empty = new char[1];
        MsiGetProperty(_handle, name, empty, ref size);
        var buffer = new char[size + 1];
        size += 1;
        Assert.Equal(0u, MsiGetProperty(_handle, name, buffer, ref size));
        return new string(buffer, 0, (int)size);
    }

    public void Dispose() => MsiCloseHandle(_handle);

    [LibraryImport("msi.dll", EntryPoint = "MsiOpenPackageExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint MsiOpenPackageEx(string path, uint options, out uint handle);

    [LibraryImport("msi.dll", EntryPoint = "MsiDoActionW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint MsiDoAction(uint handle, string action);

    [LibraryImport("msi.dll", EntryPoint = "MsiSetPropertyW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint MsiSetProperty(uint handle, string name, string value);

    [LibraryImport("msi.dll", EntryPoint = "MsiGetPropertyW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint MsiGetProperty(uint handle, string name, [Out] char[] value, ref uint size);

    [LibraryImport("msi.dll")]
    private static partial uint MsiCloseHandle(uint handle);

    [LibraryImport("msi.dll")]
    private static partial int MsiSetInternalUI(int level, IntPtr window);

    [LibraryImport("msi.dll", EntryPoint = "MsiEnableLogW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint MsiEnableLog(uint mode, string? path, uint attributes);
}
