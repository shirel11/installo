using Installo.Core.Msi.Schema;

namespace Installo.Core.Tests.Msi.Schema;

public class StandardActionsTests
{
    public static TheoryData<string> SequenceTables() => new()
    {
        "InstallExecuteSequence", "InstallUISequence", "AdminExecuteSequence", "AdminUISequence", "AdvtExecuteSequence",
    };

    private static void AssertContains(string table, params string[] actions)
    {
        var names = StandardActions.ForTable(table)!.Select(a => a.Name).ToHashSet();
        foreach (var a in actions)
        {
            Assert.Contains(a, names);
        }
    }

    [Theory]
    [MemberData(nameof(SequenceTables))]
    public void Sequence_IsStrictlyIncreasingWithUniqueNames(string table)
    {
        var list = StandardActions.ForTable(table)!;
        Assert.NotEmpty(list);
        for (var i = 1; i < list.Count; i++)
        {
            Assert.True(list[i].Sequence > list[i - 1].Sequence, $"{table}: {list[i].Name}");
        }

        Assert.Equal(list.Count, list.Select(a => a.Name).Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(SequenceTables))]
    public void SequenceTable_Exists_AndActionsFitColumn(string table)
    {
        var seq = MsiTables.All.Single(t => t.Name == table).Columns.Single(c => c.Name == "Sequence");
        Assert.All(StandardActions.ForTable(table)!, a => Assert.InRange(a.Sequence, (int)seq.MinValue!, (int)seq.MaxValue!));
    }

    [Fact]
    public void InstallExecute_HasMandatoryActionsInOrder()
    {
        AssertContains("InstallExecuteSequence", "CostInitialize", "FileCost", "CostFinalize", "InstallValidate", "InstallInitialize", "InstallFinalize");
        var s = StandardActions.InstallExecuteSequence.ToDictionary(a => a.Name, a => a.Sequence);
        Assert.True(s["CostInitialize"] < s["FileCost"] && s["FileCost"] < s["CostFinalize"]);
        Assert.True(s["CostFinalize"] < s["InstallValidate"] && s["InstallValidate"] < s["InstallInitialize"]);
        Assert.True(s["InstallInitialize"] < s["InstallFiles"] && s["InstallFiles"] < s["InstallFinalize"]);
    }

    [Fact]
    public void UiSequences_EndWithExecuteAction()
    {
        AssertContains("InstallUISequence", "CostInitialize", "FileCost", "CostFinalize", "ExecuteAction");
        AssertContains("AdminUISequence", "CostInitialize", "FileCost", "CostFinalize", "ExecuteAction");
        Assert.Equal("ExecuteAction", StandardActions.InstallUISequence[^1].Name);
        Assert.Equal("ExecuteAction", StandardActions.AdminUISequence[^1].Name);
    }

    [Fact]
    public void AdminAndAdvtExecute_HaveCoreActions()
    {
        AssertContains("AdminExecuteSequence", "CostInitialize", "FileCost", "CostFinalize", "InstallValidate", "InstallInitialize", "InstallFinalize");
        AssertContains("AdvtExecuteSequence", "CostInitialize", "CostFinalize", "InstallValidate", "InstallInitialize", "InstallFinalize");
    }

    [Fact]
    public void ForTable_UnknownReturnsNull() => Assert.Null(StandardActions.ForTable("Nope"));
}
