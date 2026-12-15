using Installo.Studio.Documents;

namespace Installo.Studio.Tests;

public class AutoSaveTests
{
    private sealed class FakeClock
    {
        public Action? Pending { get; private set; }

        public int Scheduled { get; private set; }

        public IDisposable Schedule(TimeSpan delay, Action action)
        {
            Scheduled++;
            Pending = action;
            return new Handle(this, action);
        }

        public void Fire()
        {
            Action? a = Pending;
            Pending = null;
            a?.Invoke();
        }

        private sealed class Handle(FakeClock clock, Action action) : IDisposable
        {
            public void Dispose()
            {
                if (ReferenceEquals(clock.Pending, action))
                {
                    clock.Pending = null;
                }
            }
        }
    }

    private sealed class Rig
    {
        public required StudioDocument Doc { get; init; }

        public FakeClock Clock { get; } = new();

        public List<SaveState> States { get; } = [];

        public int Saved { get; set; }

        public List<Exception> Failures { get; } = [];

        public bool CanWrite { get; set; } = true;

        public AutoSaver Saver { get; set; } = null!;
    }

    private static Rig Make(TempFolder dir, string text = "a: 1\n")
    {
        string file = dir.File("installo.yaml");
        File.WriteAllText(file, text);
        var rig = new Rig { Doc = StudioDocument.Open(file) };
        rig.Saver = new AutoSaver(() => rig.Doc, () => rig.CanWrite, rig.Clock.Schedule, _ => rig.Saved++, (_, e) => rig.Failures.Add(e), rig.States.Add);
        return rig;
    }

    private static void Edit(Rig rig, string insert)
    {
        rig.Doc.ApplyEdits(rig.Doc.Version, [new TextEdit(0, 0, insert)]);
        rig.Saver.Changed();
    }

    [Fact]
    public void Change_SchedulesAndTimerSavesToDisk()
    {
        using var dir = new TempFolder();
        Rig rig = Make(dir);
        Edit(rig, "x");
        Assert.Equal(SaveState.Unsaved, rig.States[^1]);
        Assert.NotNull(rig.Clock.Pending);
        Assert.Equal("a: 1\n", File.ReadAllText(rig.Doc.Path));
        rig.Clock.Fire();
        Assert.Equal("xa: 1\n", File.ReadAllText(rig.Doc.Path));
        Assert.Equal(1, rig.Saved);
        Assert.Equal(SaveState.Saved, rig.States[^1]);
        Assert.Contains(SaveState.Saving, rig.States);
    }

    [Fact]
    public void ReadOnlyOrDisabled_NeverSchedulesOrWrites()
    {
        using var dir = new TempFolder();
        Rig rig = Make(dir);
        rig.CanWrite = false;
        Edit(rig, "x");
        rig.Saver.Flush();
        Assert.Null(rig.Clock.Pending);
        Assert.Equal("a: 1\n", File.ReadAllText(rig.Doc.Path));
        rig.CanWrite = true;
        rig.Saver.Enabled = false;
        Edit(rig, "y");
        rig.Saver.Flush();
        Assert.Equal("a: 1\n", File.ReadAllText(rig.Doc.Path));
        Assert.Equal(SaveState.Unsaved, rig.States[^1]);
    }

    [Fact]
    public void Flush_SavesImmediatelyAndNothingWhenClean()
    {
        using var dir = new TempFolder();
        Rig rig = Make(dir);
        rig.Saver.Flush();
        Assert.Equal(0, rig.Saved);
        Edit(rig, "x");
        rig.Saver.Flush();
        Assert.Equal(1, rig.Saved);
        rig.Saver.Flush();
        Assert.Equal(1, rig.Saved);
    }

    [Fact]
    public void ChangeBackToSavedText_WritesNothing()
    {
        using var dir = new TempFolder();
        Rig rig = Make(dir);
        Edit(rig, "x");
        rig.Doc.Undo();
        rig.Saver.Changed();
        Assert.Null(rig.Clock.Pending);
        Assert.Equal(0, rig.Saved);
        Assert.Equal(SaveState.Saved, rig.States[^1]);
    }

    [Fact]
    public void NewerFileOnDisk_IsNotOverwritten()
    {
        using var dir = new TempFolder();
        Rig rig = Make(dir);
        Edit(rig, "x");
        File.WriteAllText(rig.Doc.Path, "other: 2\n");
        rig.Clock.Fire();
        Assert.Equal("other: 2\n", File.ReadAllText(rig.Doc.Path));
        Assert.Equal(0, rig.Saved);
        Assert.Empty(rig.Failures);
        Assert.Equal(SaveState.Unsaved, rig.States[^1]);
    }

    [Fact]
    public void FailedSave_IsReportedOnceUntilTheNextChange()
    {
        using var dir = new TempFolder();
        Rig rig = Make(dir);
        Edit(rig, "x");
        using (new FileStream(rig.Doc.Path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            rig.Clock.Fire();
            rig.Saver.Flush();
            rig.Saver.Flush();
        }

        Assert.Single(rig.Failures);
        Assert.Equal(SaveState.Unsaved, rig.States[^1]);
        Edit(rig, "y");
        rig.Clock.Fire();
        Assert.Equal("yxa: 1\n", File.ReadAllText(rig.Doc.Path));
    }

    [Fact]
    public void Settings_DefaultOnAndPersist()
    {
        using var dir = new TempFolder();
        string file = dir.File("settings.json");
        Assert.True(new StudioSettings(file).AutoSave);
        new StudioSettings(file).SetAutoSave(false);
        Assert.False(new StudioSettings(file).AutoSave);
        File.WriteAllText(file, "not json");
        Assert.True(new StudioSettings(file).AutoSave);
    }

    [Fact]
    public void Loc_HasAutoSaveTexts()
    {
        Assert.True(Shell.Loc.IsComplete);
        Assert.Contains("autoSave", Shell.Loc.Keys);
    }
}
