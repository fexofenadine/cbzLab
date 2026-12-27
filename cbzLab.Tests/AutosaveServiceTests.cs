using cbzLab.Services;

namespace cbzLab.Tests;

//runs against a throwaway config directory (TestConfig), so it never touches a real user's
//%appdata%\cbzLab - which also makes ClearSession() safe to test here
public class AutosaveServiceTests : IDisposable
{
    private readonly TestConfig _cfg = new();
    private readonly AutosaveService _autosave;
    private readonly string _fakePath = Path.Combine(Path.GetTempPath(), "cbzLabTests_autosave_probe_" + Guid.NewGuid() + ".cbz");

    public AutosaveServiceTests() => _autosave = NewSession();

    private AutosaveService NewSession() => new(_cfg.Settings, _cfg.Log);

    public void Dispose()
    {
        _autosave.Dispose();
        _cfg.Dispose();
    }

    private static Dictionary<string, string> Series(string value) => new() { ["Series"] = value };

    //what the next start sees after this session dies: its lock goes, its drafts stay
    private List<AutosaveDraft> AfterCrash()
    {
        _autosave.Dispose();
        using var next = NewSession();
        return next.LoadLeftovers();
    }

    [Fact]
    public void ADraftIsOfferedAfterACrash()
    {
        _autosave.Save(_fakePath, new Dictionary<string, string> { ["Series"] = "Saga" });

        var found = AfterCrash().SingleOrDefault(d => d.OriginalPath == _fakePath);

        Assert.NotNull(found);
        Assert.Equal("Saga", found!.Values["Series"]);
    }

    [Fact]
    public void Save_OverwritesAPreviousDraftForTheSamePath()
    {
        _autosave.Save(_fakePath, new Dictionary<string, string> { ["Series"] = "First" });
        _autosave.Save(_fakePath, new Dictionary<string, string> { ["Series"] = "Second" });

        var found = AfterCrash().Single(d => d.OriginalPath == _fakePath);

        Assert.Equal("Second", found.Values["Series"]);
    }

    [Fact]
    public void Clear_RemovesTheDraftForThatPath()
    {
        _autosave.Save(_fakePath, new Dictionary<string, string> { ["Series"] = "Saga" });
        _autosave.Clear(_fakePath);

        Assert.DoesNotContain(AfterCrash(), d => d.OriginalPath == _fakePath);
    }

    [Fact]
    public void Clear_OnAPathWithNoDraft_DoesNotThrow()
    {
        var neverSaved = Path.Combine(Path.GetTempPath(), "cbzLabTests_never_saved_" + Guid.NewGuid() + ".cbz");
        Assert.Null(Record.Exception(() => _autosave.Clear(neverSaved)));
    }

    [Fact]
    public void ACleanExitLeavesNoDrafts()
    {
        _autosave.Save(_fakePath, new Dictionary<string, string> { ["Series"] = "A" });
        _autosave.Save(_fakePath + "2", new Dictionary<string, string> { ["Series"] = "B" });
        _autosave.ClearSession();

        Assert.Empty(AfterCrash());
    }

    [Fact]
    public void ARunningSessionsDraftsAreNeitherOfferedNorClearedByAnother()
    {
        _autosave.Save(_fakePath, Series("mine"));
        using (var other = NewSession())
        {
            Assert.Empty(other.LoadLeftovers());
            other.Clear(_fakePath);
            other.ClearSession();
        }

        Assert.Equal("mine", AfterCrash().Single().Values["Series"]);
    }

    [Fact]
    public void ACleanExitKeepsDraftsThatCouldNotBeOfferedYet()
    {
        _autosave.Save(_fakePath, Series("offline"));
        _autosave.Dispose();
        using (var next = NewSession())
            next.ClearSession();

        using var later = NewSession();
        Assert.Single(later.LoadLeftovers());
        later.ClearLeftover(_fakePath);
        Assert.Empty(later.LoadLeftovers());
    }

    [Fact]
    public void DraftsFromBeforeSessionsHadFoldersAreStillOffered()
    {
        _autosave.Save(_fakePath, Series("old"));
        var root = Path.Combine(_cfg.Settings.ConfigDir, "autosave");
        var draft = Directory.GetFiles(root, "*.json", SearchOption.AllDirectories).Single();
        File.Move(draft, Path.Combine(root, Path.GetFileName(draft)));

        Assert.Equal("old", _autosave.LoadLeftovers().Single().Values["Series"]);
    }
}
